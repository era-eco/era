using System;
using System.Collections.Generic;
using System.Linq;
using Era.Stage0;

namespace Era.Runtime
{
    public sealed class X64ConversionResult
    {
        public X64Buffer Buffer;
        public PeImportTable Imports;
        public RuntimeDataLayout Layout;
    }

    public sealed class X64NativeConverter
    {
        private readonly LoadedProgram _prog;
        private readonly bool _returnToHost;
        private readonly X64Buffer _buf = new X64Buffer();
        private readonly RuntimeDataLayout _layout = new RuntimeDataLayout();
        private readonly PeImportTable _imports;
        private readonly bool _usesNet;

        private X64NativeConverter(LoadedProgram prog, bool returnToHost)
        {
            _prog = prog;
            _returnToHost = returnToHost;
            _usesNet = CheckUsesNet(prog.Module);
            _imports = new PeImportTable(_usesNet);
        }

        public static X64ConversionResult Convert(LoadedProgram prog, bool returnToHost)
        {
            X64NativeConverter conv = new X64NativeConverter(prog, returnToHost);
            return conv.Build();
        }

        private static bool CheckUsesNet(ErnModule mod)
        {
            for (int f = 0; f < mod.Functions.Count; f++)
            {
                List<ErnInstr> ins = mod.Functions[f].Instructions;
                for (int i = 0; i < ins.Count; i++)
                {
                    if (ins[i].Op == ErnOp.CallIntrinsic)
                    {
                        ErnIntrinsic intr = (ErnIntrinsic)ins[i].A;
                        if (intr >= ErnIntrinsic.NetListen && intr <= ErnIntrinsic.NetClose) return true;
                    }
                }
            }
            return false;
        }

        private X64ConversionResult Build()
        {
            AllocateRuntimeData();
            BuildTypeMetadataRdata();
            EmitProgramEntry();

            for (int i = 0; i < _prog.Module.Functions.Count; i++)
            {
                EmitFunction(_prog.Module.Functions[i]);
            }

            X64RuntimeEmitters rt = new X64RuntimeEmitters(_buf, _imports, _layout, _usesNet);
            rt.EmitAll();

            _buf.ResolveAndPatch(_imports.Data.Length);

            return new X64ConversionResult
            {
                Buffer = _buf,
                Imports = _imports,
                Layout = _layout
            };
        }

        private void AllocateRuntimeData()
        {
            _layout.ImageBaseOffset = _buf.AllocData(8);
            _layout.HeapOffset = _buf.AllocData(8);
            _layout.StdOutOffset = _buf.AllocData(8);
            _layout.StdInOffset = _buf.AllocData(8);
            _layout.TypeTablePtrOffset = _buf.AllocData(8);
            _layout.ConstStrTablePtrOffset = _buf.AllocData(8);
            _layout.WsaReadyOffset = _buf.AllocData(8);
            _layout.CmdArgsListOffset = _buf.AllocData(8);

            _layout.CrlfRdataOffset = _buf.AddRdataUtf8Z("\r\n");
            _layout.TrueStrDataOffset = AllocStaticStringDesc("true");
            _layout.FalseStrDataOffset = AllocStaticStringDesc("false");
            _layout.NullStrDataOffset = AllocStaticStringDesc("null");
            _layout.EmptyStrDataOffset = AllocStaticStringDesc("");

            _layout.ConstStrCount = _prog.StringConstIndexes.Count;
            _layout.ConstStrArrayOffset = _buf.AllocData(Math.Max(24, _layout.ConstStrCount * 24));

            for (int i = 0; i < _prog.StringConstIndexes.Count; i++)
            {
                int constIdx = _prog.StringConstIndexes[i];
                string val = _prog.Module.Constants[constIdx].StringValue ?? "";
                int utf8Len = System.Text.Encoding.UTF8.GetByteCount(val);
                int rdataOff = _buf.AddRdataUtf8Z(val);
                int descOff = _layout.ConstStrArrayOffset + i * 24;
                _buf.PatchDataI64(descOff, 2); // String TypeId
                _buf.AddDataRvaRef(descOff + 8, FixupSection.Rdata, rdataOff);
                _buf.PatchDataI64(descOff + 16, utf8Len);
            }
        }

        private int AllocStaticStringDesc(string value)
        {
            int utf8Len = System.Text.Encoding.UTF8.GetByteCount(value);
            int rdataOff = _buf.AddRdataUtf8Z(value);
            int descOff = _buf.AllocData(24);
            _buf.PatchDataI64(descOff, 2);
            _buf.AddDataRvaRef(descOff + 8, FixupSection.Rdata, rdataOff);
            _buf.PatchDataI64(descOff + 16, utf8Len);
            return descOff;
        }

        private int GetStringTableIndex(int constIdx)
        {
            int idx;
            if (_prog.ConstPoolToStringTableIdx.TryGetValue(constIdx, out idx)) return idx;
            return -1;
        }

        private void BuildTypeMetadataRdata()
        {
            // Align to 8 bytes inside .rdata
            while ((_buf.Rdata.Count % 8) != 0) _buf.Rdata.Add(0);
            int tableBase = _buf.Rdata.Count;
            _layout.TypeTableRdataOffset = tableBase;

            int typeCount = _prog.Types.Count;
            WriteRdataI32(typeCount);

            // Reserve TypeEntry[typeCount] (40 bytes each)
            int entriesStart = _buf.Rdata.Count;
            for (int i = 0; i < typeCount * 40; i++) _buf.Rdata.Add(0);

            for (int i = 0; i < typeCount; i++)
            {
                LoadedType lt = _prog.Types[i];
                ErnTypeDesc td = lt.Desc;
                int entryPos = entriesStart + i * 40;

                _buf.PatchRdataI32(entryPos + 0, td.TypeId);
                _buf.PatchRdataI32(entryPos + 4, GetStringTableIndex(td.NameConstIdx));
                _buf.PatchRdataI32(entryPos + 8, GetStringTableIndex(td.PackageConstIdx));
                _buf.PatchRdataI32(entryPos + 12, td.Flags);
                if (td.DefaultCtorFuncId >= 0)
                {
                    _buf.AddRdataTextRvaRef(entryPos + 16, "fn_" + td.DefaultCtorFuncId);
                }
                _buf.PatchRdataI32(entryPos + 20, td.Fields.Count);

                int fieldsOffsetRel = _buf.Rdata.Count - tableBase;
                _buf.PatchRdataI32(entryPos + 24, fieldsOffsetRel);
                for (int f = 0; f < td.Fields.Count; f++)
                {
                    WriteRdataI32(GetStringTableIndex(td.Fields[f].NameConstIdx));
                    WriteRdataI32(td.Fields[f].TypeId);
                    WriteRdataI32(td.Fields[f].ByteOffset);
                }

                _buf.PatchRdataI32(entryPos + 28, td.Methods.Count);
                int methodsOffsetRel = _buf.Rdata.Count - tableBase;
                _buf.PatchRdataI32(entryPos + 32, methodsOffsetRel);
                _buf.PatchRdataI32(entryPos + 36, lt.ObjectByteSize);

                int methodsBase = _buf.Rdata.Count;
                for (int m = 0; m < td.Methods.Count * 28; m++) _buf.Rdata.Add(0);

                for (int m = 0; m < td.Methods.Count; m++)
                {
                    ErnMethodDesc md = td.Methods[m];
                    int mPos = methodsBase + m * 28;
                    _buf.PatchRdataI32(mPos + 0, GetStringTableIndex(md.NameConstIdx));
                    _buf.AddRdataTextRvaRef(mPos + 4, "fn_" + md.IrFuncId);
                    _buf.PatchRdataI32(mPos + 8, md.IsStatic ? 1 : 0);
                    _buf.PatchRdataI32(mPos + 12, md.ReturnTypeId);
                    _buf.PatchRdataI32(mPos + 16, md.ParamTypeIds.Count);
                    int paramsOffsetRel = _buf.Rdata.Count - tableBase;
                    _buf.PatchRdataI32(mPos + 20, paramsOffsetRel);

                    for (int p = 0; p < md.ParamTypeIds.Count; p++)
                    {
                        int pNameIdx = p < md.ParamNameConstIds.Count ? GetStringTableIndex(md.ParamNameConstIds[p]) : -1;
                        WriteRdataI32(pNameIdx);
                        WriteRdataI32(md.ParamTypeIds[p]);
                    }
                }
            }
        }

        private void WriteRdataI32(int val)
        {
            _buf.Rdata.AddRange(BitConverter.GetBytes(val));
        }

        private void EmitProgramEntry()
        {
            // Entry at .text offset 0
            _buf.Mark("_start");
            _buf.B(0x48, 0x83, 0xEC, 0x28); // align stack + 32B shadow space
            _buf.CallLabel("era_init_runtime");
            _buf.CallLabel("fn_" + _prog.Module.EntryFuncId);
            if (_returnToHost)
            {
                _buf.B(0x48, 0x83, 0xC4, 0x28, 0xC3); // return EAX to EreHost
            }
            else
            {
                _buf.B(0x89, 0xC1); // ecx = exit code
                _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
                _buf.B(0x0F, 0x0B);
            }
        }

        private void EmitFunction(ErnFunc fn)
        {
            string fnLabel = "fn_" + fn.FuncId;
            string retLabel = fnLabel + "_ret";
            _buf.Mark(fnLabel);

            int maxOutArgs = 4;
            for (int i = 0; i < fn.Instructions.Count; i++)
            {
                if (fn.Instructions[i].Args.Count > maxOutArgs) maxOutArgs = fn.Instructions[i].Args.Count;
            }
            int localsBytes = Math.Max(1, fn.LocalSlotCount) * 8;
            int outAreaBytes = 32 + Math.Max(0, maxOutArgs - 4) * 8;
            int frameSize = ((localsBytes + outAreaBytes + 15) & ~15);

            _buf.B(0x55, 0x48, 0x89, 0xE5); // push rbp; mov rbp, rsp
            if (frameSize <= 127) _buf.B(0x48, 0x83, 0xEC, (byte)frameSize);
            else { _buf.B(0x48, 0x81, 0xEC); _buf.I32(frameSize); }

            for (int p = 0; p < fn.ParamTypeIds.Count; p++)
            {
                if (p == 0) _buf.StoreSlot(0, 1);
                else if (p == 1) _buf.StoreSlot(1, 2);
                else if (p == 2) _buf.StoreSlot(2, 8);
                else if (p == 3) _buf.StoreSlot(3, 9);
                else
                {
                    _buf.LoadInArgRbp(0, p);
                    _buf.StoreSlot(p, 0);
                }
            }

            for (int i = 0; i < fn.Instructions.Count; i++)
            {
                EmitInstruction(fn, fn.Instructions[i], retLabel);
            }

            _buf.B(0x31, 0xC0); // xor eax, eax
            _buf.Mark(retLabel);
            _buf.B(0x48, 0x89, 0xEC, 0x5D, 0xC3);
        }

        private void EmitInstruction(ErnFunc fn, ErnInstr ins, string retLabel)
        {
            string lblPrefix = "L_" + fn.FuncId + "_";
            switch (ins.Op)
            {
                case ErnOp.Nop: break;
                case ErnOp.ConstI64:
                {
                    long v = _prog.Module.Constants[ins.A].IntValue;
                    _buf.MovRaxImm64(v);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                }
                case ErnOp.ConstStr:
                {
                    int strIdx = GetStringTableIndex(ins.A);
                    int descOff = _layout.ConstStrArrayOffset + strIdx * 24;
                    _buf.LeaRegSection(0, FixupSection.Data, descOff);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                }
                case ErnOp.ConstBool:
                    _buf.MovRaxImm32(ins.A != 0 ? 1 : 0);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.ConstNull:
                    _buf.B(0x31, 0xC0);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.Mov:
                    _buf.LoadSlot(0, ins.A);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.AddI64:
                    _buf.LoadSlot(0, ins.A); _buf.LoadSlot(1, ins.B);
                    _buf.B(0x48, 0x01, 0xC8);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.SubI64:
                    _buf.LoadSlot(0, ins.A); _buf.LoadSlot(1, ins.B);
                    _buf.B(0x48, 0x29, 0xC8);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.MulI64:
                    _buf.LoadSlot(0, ins.A); _buf.LoadSlot(1, ins.B);
                    _buf.B(0x48, 0x0F, 0xAF, 0xC1);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.DivI64:
                case ErnOp.ModI64:
                {
                    string okDiv = _buf.NewLabel("divok");
                    _buf.LoadSlot(0, ins.A); _buf.LoadSlot(1, ins.B);
                    _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x85, okDiv);
                    _buf.MovRcxImm32(6);
                    _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
                    _buf.B(0x0F, 0x0B);
                    _buf.Mark(okDiv);
                    _buf.B(0x48, 0x99, 0x48, 0xF7, 0xF9); // cqo; idiv rcx
                    if (ins.Op == ErnOp.ModI64) _buf.B(0x48, 0x89, 0xD0); // mov rax, rdx
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                }
                case ErnOp.NegI64:
                    _buf.LoadSlot(0, ins.A);
                    _buf.B(0x48, 0xF7, 0xD8);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.CmpEq:
                case ErnOp.CmpNe:
                case ErnOp.CmpLt:
                case ErnOp.CmpLe:
                case ErnOp.CmpGt:
                case ErnOp.CmpGe:
                {
                    _buf.LoadSlot(0, ins.A); _buf.LoadSlot(1, ins.B);
                    _buf.B(0x48, 0x39, 0xC8);
                    byte cc = ins.Op == ErnOp.CmpEq ? (byte)0x94 :
                              ins.Op == ErnOp.CmpNe ? (byte)0x95 :
                              ins.Op == ErnOp.CmpLt ? (byte)0x9C :
                              ins.Op == ErnOp.CmpLe ? (byte)0x9E :
                              ins.Op == ErnOp.CmpGt ? (byte)0x9F : (byte)0x9D;
                    _buf.B(0x0F, cc, 0xC0, 0x48, 0x0F, 0xB6, 0xC0);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                }
                case ErnOp.NotBool:
                    _buf.LoadSlot(0, ins.A);
                    _buf.B(0x48, 0x85, 0xC0, 0x0F, 0x94, 0xC0, 0x48, 0x0F, 0xB6, 0xC0);
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.ConcatStr:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B);
                    _buf.CallLabel("era_str_concat");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.EqStr:
                case ErnOp.NeStr:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B);
                    _buf.CallLabel("era_str_eq");
                    if (ins.Op == ErnOp.NeStr) _buf.B(0x48, 0x83, 0xF0, 0x01); // xor rax, 1
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.IntToStr:
                    _buf.LoadSlot(1, ins.A);
                    _buf.CallLabel("era_int_to_str");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.BoolToStr:
                    _buf.LoadSlot(1, ins.A);
                    _buf.CallLabel("era_bool_to_str");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.StrLen:
                    _buf.LoadSlot(1, ins.A);
                    _buf.CallLabel("era_str_len");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.StrByteAt:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B);
                    _buf.CallLabel("era_str_byte_at");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.StrSlice:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B); _buf.LoadSlot(8, ins.C);
                    _buf.CallLabel("era_str_slice");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.StrFromByte:
                    _buf.LoadSlot(1, ins.A);
                    _buf.CallLabel("era_str_from_byte");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.StrIndexOf:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B);
                    _buf.CallLabel("era_str_index_of");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.NewObj:
                {
                    LoadedType lt = _prog.TypesById[ins.A];
                    _buf.MovRcxImm32(lt.ObjectByteSize);
                    _buf.CallLabel("era_alloc");
                    _buf.B(0x48, 0xC7, 0x00); _buf.I32(lt.Desc.TypeId); // mov qword [rax], TypeId
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                }
                case ErnOp.GetField:
                    _buf.LoadSlot(0, ins.A);
                    _buf.B(0x48, 0x8B, 0x80); _buf.I32(ins.B); // mov rax, [rax + byteOffset]
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.SetField:
                    _buf.LoadSlot(1, ins.A);
                    _buf.LoadSlot(0, ins.C);
                    _buf.B(0x48, 0x89, 0x81); _buf.I32(ins.B); // mov [rcx + byteOffset], rax
                    break;
                case ErnOp.NewList:
                    _buf.MovRcxImm32(ins.A);
                    _buf.CallLabel("era_list_new");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.ListAdd:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B);
                    _buf.CallLabel("era_list_add");
                    if (ins.Dst >= 0) _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.ListGet:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B);
                    _buf.CallLabel("era_list_get");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.ListSet:
                    _buf.LoadSlot(1, ins.A); _buf.LoadSlot(2, ins.B); _buf.LoadSlot(8, ins.C);
                    _buf.CallLabel("era_list_set");
                    if (ins.Dst >= 0) _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.ListLen:
                    _buf.LoadSlot(1, ins.A);
                    _buf.CallLabel("era_list_len");
                    _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.PrintI64:
                    _buf.LoadSlot(1, ins.A); _buf.CallLabel("era_print_i64"); break;
                case ErnOp.PrintStr:
                    _buf.LoadSlot(1, ins.A); _buf.CallLabel("era_print_str"); break;
                case ErnOp.PrintBool:
                    _buf.LoadSlot(1, ins.A); _buf.CallLabel("era_print_bool"); break;
                case ErnOp.PrintObj:
                    _buf.LoadSlot(1, ins.A); _buf.CallLabel("era_print_obj"); break;
                case ErnOp.Label:
                    _buf.Mark(lblPrefix + ins.A); break;
                case ErnOp.Jmp:
                    _buf.Jmp(lblPrefix + ins.A); break;
                case ErnOp.JmpIfFalse:
                    _buf.LoadSlot(0, ins.A);
                    _buf.B(0x48, 0x85, 0xC0);
                    _buf.Jcc(0x84, lblPrefix + ins.B);
                    break;
                case ErnOp.Call:
                    PassCallArgs(ins.Args);
                    _buf.CallLabel("fn_" + ins.A);
                    if (ins.Dst >= 0) _buf.StoreSlot(ins.Dst, 0);
                    break;
                case ErnOp.CallIntrinsic:
                    EmitIntrinsicCall(ins);
                    break;
                case ErnOp.Ret:
                    if (ins.Dst >= 0) _buf.LoadSlot(0, ins.Dst);
                    else _buf.B(0x31, 0xC0);
                    _buf.Jmp(retLabel);
                    break;
                default:
                    throw new Exception("Unsupported .ern opcode: " + ins.Op);
            }
        }

        private void PassCallArgs(List<int> args)
        {
            for (int i = args.Count - 1; i >= 4; i--)
            {
                _buf.LoadSlot(0, args[i]);
                _buf.StoreOutArgRsp(i - 4, 0);
            }
            if (args.Count > 0) _buf.LoadSlot(1, args[0]);
            if (args.Count > 1) _buf.LoadSlot(2, args[1]);
            if (args.Count > 2) _buf.LoadSlot(8, args[2]);
            if (args.Count > 3) _buf.LoadSlot(9, args[3]);
        }

        private void EmitIntrinsicCall(ErnInstr ins)
        {
            ErnIntrinsic intr = (ErnIntrinsic)ins.A;
            if (intr == ErnIntrinsic.RawAsStr || intr == ErnIntrinsic.StrAsRaw)
            {
                _buf.LoadSlot(0, ins.Args[0]);
                if (ins.Dst >= 0) _buf.StoreSlot(ins.Dst, 0);
                return;
            }

            PassCallArgs(ins.Args);
            string target;
            switch (intr)
            {
                case ErnIntrinsic.IoReadByte: target = "era_io_read_byte"; break;
                case ErnIntrinsic.IoWriteByte: target = "era_io_write_byte"; break;
                case ErnIntrinsic.IoWriteStr: target = "era_io_write_str"; break;
                case ErnIntrinsic.SystemExit: target = "era_system_exit"; break;
                case ErnIntrinsic.SystemClockMicros: target = "era_clock_micros"; break;
                case ErnIntrinsic.SystemReadFileText: target = "era_read_file_text"; break;
                case ErnIntrinsic.SystemWriteFileBytes: target = "era_write_file_bytes"; break;
                case ErnIntrinsic.SystemArgCount: target = "era_arg_count"; break;
                case ErnIntrinsic.SystemArgGet: target = "era_arg_get"; break;
                case ErnIntrinsic.SystemGetEnv: target = "era_get_env"; break;
                case ErnIntrinsic.SystemFileExists: target = "era_file_exists"; break;
                case ErnIntrinsic.NetListen: target = "era_net_listen"; break;
                case ErnIntrinsic.NetAccept: target = "era_net_accept"; break;
                case ErnIntrinsic.NetRecvStr: target = "era_net_recv_str"; break;
                case ErnIntrinsic.NetSendStr: target = "era_net_send_str"; break;
                case ErnIntrinsic.NetClose: target = "era_net_close"; break;
                case ErnIntrinsic.TypeCount: target = "era_type_count"; break;
                case ErnIntrinsic.TypeName: target = "era_type_name"; break;
                case ErnIntrinsic.TypeIsService: target = "era_type_is_service"; break;
                case ErnIntrinsic.TypeNewDefault: target = "era_type_new_default"; break;
                case ErnIntrinsic.TypeMethodCount: target = "era_type_method_count"; break;
                case ErnIntrinsic.TypeMethodName: target = "era_type_method_name"; break;
                case ErnIntrinsic.TypeMethodParamCount: target = "era_type_method_param_count"; break;
                case ErnIntrinsic.TypeMethodParamName: target = "era_type_method_param_name"; break;
                case ErnIntrinsic.TypeMethodParamType: target = "era_type_method_param_type"; break;
                case ErnIntrinsic.TypeMethodReturnType: target = "era_type_method_return_type"; break;
                case ErnIntrinsic.TypeMethodInvoke: target = "era_type_method_invoke"; break;
                case ErnIntrinsic.TypeFieldCount: target = "era_type_field_count"; break;
                case ErnIntrinsic.TypeFieldName: target = "era_type_field_name"; break;
                case ErnIntrinsic.TypeFieldType: target = "era_type_field_type"; break;
                case ErnIntrinsic.ObjTypeId: target = "era_obj_type_id"; break;
                case ErnIntrinsic.ObjReadFieldByIndex: target = "era_obj_read_field_by_index"; break;
                case ErnIntrinsic.StrToInt: target = "era_str_to_int"; break;
                default: throw new Exception("Unhandled intrinsic: " + intr);
            }
            _buf.CallLabel(target);
            if (ins.Dst >= 0) _buf.StoreSlot(ins.Dst, 0);
        }
    }
}
