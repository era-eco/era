using System;
using System.Collections.Generic;
using Era.Stage0;

namespace Era.Runtime
{
    public sealed class RuntimeDataLayout
    {
        public int ImageBaseOffset;
        public int HeapOffset;
        public int StdOutOffset;
        public int StdInOffset;
        public int TypeTablePtrOffset;
        public int ConstStrTablePtrOffset;
        public int WsaReadyOffset;
        public int CmdArgsListOffset;
        public int ConstStrArrayOffset;
        public int ConstStrCount;
        public int TypeTableRdataOffset;
        public int TrueStrDataOffset;
        public int FalseStrDataOffset;
        public int NullStrDataOffset;
        public int CrlfRdataOffset;
        public int EmptyStrDataOffset;
    }

    public sealed class X64RuntimeEmitters
    {
        private readonly X64Buffer _buf;
        private readonly PeImportTable _imports;
        private readonly RuntimeDataLayout _layout;
        private readonly bool _includeNet;

        public X64RuntimeEmitters(X64Buffer buf, PeImportTable imports, RuntimeDataLayout layout, bool includeNet)
        {
            _buf = buf;
            _imports = imports;
            _layout = layout;
            _includeNet = includeNet;
        }

        private void EmitPrologue(int frameBytes)
        {
            // Saves RBX, RSI, RDI, R12 (32B) + RBP (8B) + retaddr (8B) = 48B => RSP 16-aligned!
            _buf.B(0x53, 0x56, 0x57, 0x41, 0x54); // push rbx, rsi, rdi, r12
            _buf.B(0x55, 0x48, 0x89, 0xE5);       // push rbp; mov rbp, rsp
            int aligned = (frameBytes + 15) & ~15;
            if (aligned > 0)
            {
                if (aligned <= 127) _buf.B(0x48, 0x83, 0xEC, (byte)aligned);
                else { _buf.B(0x48, 0x81, 0xEC); _buf.I32(aligned); }
            }
        }

        private void EmitEpilogue()
        {
            _buf.B(0x48, 0x89, 0xEC, 0x5D);       // mov rsp, rbp; pop rbp
            _buf.B(0x41, 0x5C, 0x5F, 0x5E, 0x5B); // pop r12, rdi, rsi, rbx
            _buf.B(0xC3);                         // ret
        }

        public void EmitAll()
        {
            EmitInitRuntime();
            EmitAllocAndRealloc();
            EmitMemcpy();
            EmitStrings();
            EmitNumbersAndConvert();
            EmitLists();
            EmitIoAndPrint();
            EmitSystemAndFiles();
            EmitTypeReflection();
            if (_includeNet) EmitWinsock();
        }

        private void EmitInitRuntime()
        {
            // void era_init_runtime()
            _buf.Mark("era_init_runtime");
            EmitPrologue(48);

            // Compute ImageBase from TextRva (0x1000) via anchor at text offset 0
            _buf.LeaRegSection(3, FixupSection.Text, 0); // rbx = addr of .text[0]
            _buf.B(0x48, 0x81, 0xEB); _buf.U32(0x1000);  // sub rbx, 0x1000 => rbx = ImageBase
            _buf.MovMemData64Reg(_layout.ImageBaseOffset, 3);

            // TypeTablePtr
            _buf.LeaRegSection(0, FixupSection.Rdata, _layout.TypeTableRdataOffset);
            _buf.MovMemData64Reg(_layout.TypeTablePtrOffset, 0);

            // ConstStrTablePtr
            _buf.LeaRegSection(0, FixupSection.Data, _layout.ConstStrArrayOffset);
            _buf.MovMemData64Reg(_layout.ConstStrTablePtrOffset, 0);

            // Fix up static literal Strings stored in .data (+8 holds RVA -> add ImageBase)
            // Helper loop covers ConstStrArray plus True/False/Null/Empty descriptors if stored right before or individually.
            _buf.LeaRegSection(6, FixupSection.Data, _layout.TrueStrDataOffset);  _buf.B(0x48, 0x01, 0x5E, 0x08); // add [rsi+8], rbx
            _buf.LeaRegSection(6, FixupSection.Data, _layout.FalseStrDataOffset); _buf.B(0x48, 0x01, 0x5E, 0x08);
            _buf.LeaRegSection(6, FixupSection.Data, _layout.NullStrDataOffset);  _buf.B(0x48, 0x01, 0x5E, 0x08);
            _buf.LeaRegSection(6, FixupSection.Data, _layout.EmptyStrDataOffset); _buf.B(0x48, 0x01, 0x5E, 0x08);

            if (_layout.ConstStrCount > 0)
            {
                string doneStrs = _buf.NewLabel("init_str_done");
                string loopStrs = _buf.NewLabel("init_str_loop");
                _buf.LeaRegSection(7, FixupSection.Data, _layout.ConstStrArrayOffset); // rdi
                _buf.B(0x48, 0xC7, 0xC1); _buf.I32(_layout.ConstStrCount); // rcx = count
                _buf.Mark(loopStrs);
                _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, doneStrs);
                _buf.B(0x48, 0x01, 0x5F, 0x08); // add [rdi+8], rbx
                _buf.B(0x48, 0x83, 0xC7, 24);   // add rdi, 24
                _buf.B(0x48, 0xFF, 0xC9);       // dec rcx
                _buf.Jmp(loopStrs);
                _buf.Mark(doneStrs);
            }

            // GetProcessHeap -> DataHeap
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetProcessHeap"));
            _buf.MovMemData64Reg(_layout.HeapOffset, 0);

            // GetStdHandle(-11) -> DataStdOut
            _buf.MovRcxImm32(-11);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetStdHandle"));
            _buf.MovMemData64Reg(_layout.StdOutOffset, 0);

            // GetStdHandle(-10) -> DataStdIn
            _buf.MovRcxImm32(-10);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetStdHandle"));
            _buf.MovMemData64Reg(_layout.StdInOffset, 0);

            EmitEpilogue();
        }

        private void EmitAllocAndRealloc()
        {
            // void* era_alloc(rcx = sizeBytes)
            string failAlloc = _buf.NewLabel("alloc_fail");
            string okAlloc = _buf.NewLabel("alloc_ok");
            _buf.Mark("era_alloc");
            EmitPrologue(48);
            _buf.B(0x48, 0x85, 0xC9); // test rcx, rcx
            string nonZero = _buf.NewLabel("alloc_nz");
            _buf.Jcc(0x85, nonZero);
            _buf.MovRcxImm32(8);
            _buf.Mark(nonZero);
            _buf.B(0x49, 0x89, 0xC8); // mov r8, rcx (size)
            _buf.MovRegMemData64(1, _layout.HeapOffset); // rcx = heap
            _buf.MovRdxImm32(8); // rdx = HEAP_ZERO_MEMORY
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "HeapAlloc"));
            _buf.B(0x48, 0x85, 0xC0);
            _buf.Jcc(0x85, okAlloc);
            _buf.Mark(failAlloc);
            _buf.MovRcxImm32(5);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
            _buf.B(0x0F, 0x0B);
            _buf.Mark(okAlloc);
            EmitEpilogue();

            // void* era_realloc(rcx = ptr, rdx = newSize)
            string failRealloc = _buf.NewLabel("realloc_fail");
            string okRealloc = _buf.NewLabel("realloc_ok");
            _buf.Mark("era_realloc");
            EmitPrologue(48);
            _buf.B(0x49, 0x89, 0xD1); // mov r9, rdx (size)
            _buf.B(0x49, 0x89, 0xC8); // mov r8, rcx (ptr)
            _buf.MovRegMemData64(1, _layout.HeapOffset); // rcx = heap
            _buf.MovRdxImm32(8); // rdx = HEAP_ZERO_MEMORY
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "HeapReAlloc"));
            _buf.B(0x48, 0x85, 0xC0);
            _buf.Jcc(0x85, okRealloc);
            _buf.Mark(failRealloc);
            _buf.MovRcxImm32(5);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
            _buf.B(0x0F, 0x0B);
            _buf.Mark(okRealloc);
            EmitEpilogue();
        }

        private void EmitMemcpy()
        {
            // void era_memcpy(rcx = dst, rdx = src, r8 = count)
            _buf.Mark("era_memcpy");
            _buf.B(0x57, 0x56);             // push rdi; push rsi
            _buf.B(0x48, 0x89, 0xCF);       // mov rdi, rcx
            _buf.B(0x48, 0x89, 0xD6);       // mov rsi, rdx
            _buf.B(0x4C, 0x89, 0xC1);       // mov rcx, r8
            _buf.B(0xFC, 0xF3, 0xA4);       // cld; rep movsb
            _buf.B(0x5E, 0x5F, 0xC3);       // pop rsi; pop rdi; ret
        }

        private void EmitStrings()
        {
            // String* era_str_from_parts(rcx = utf8Ptr, rdx = len)
            _buf.Mark("era_str_from_parts");
            EmitPrologue(48);
            _buf.B(0x48, 0x89, 0xCB); // mov rbx, rcx
            _buf.B(0x48, 0x89, 0xD6); // mov rsi, rdx
            _buf.MovRcxImm32(24);
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0xC7, 0x00, 0x02, 0x00, 0x00, 0x00); // mov qword [rax], 2 (String TypeId)
            _buf.B(0x48, 0x89, 0x58, 0x08); // mov [rax+8], rbx
            _buf.B(0x48, 0x89, 0x70, 0x10); // mov [rax+16], rsi
            EmitEpilogue();

            // String* era_str_concat(rcx = s1, rdx = s2)
            _buf.Mark("era_str_concat");
            EmitPrologue(64);
            _buf.B(0x48, 0x89, 0xCB); // rbx = s1
            _buf.B(0x48, 0x89, 0xD6); // rsi = s2
            _buf.B(0x4C, 0x8B, 0x63, 0x10); // mov r12, [rbx+16] (len1)
            _buf.B(0x48, 0x8B, 0x4E, 0x10); // mov rcx, [rsi+16] (len2)
            _buf.B(0x4C, 0x01, 0xE1);       // add rcx, r12 (totalLen)
            _buf.B(0x48, 0x89, 0xCF);       // rdi = totalLen
            _buf.B(0x48, 0xFF, 0xC1);       // inc rcx (for NUL)
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0x45, 0xF8); // [rbp-8] = buf
            // copy s1
            _buf.B(0x48, 0x89, 0xC1);       // rcx = buf
            _buf.B(0x48, 0x8B, 0x53, 0x08); // rdx = s1.ptr
            _buf.B(0x4D, 0x89, 0xE0);       // r8 = len1
            _buf.CallLabel("era_memcpy");
            // copy s2
            _buf.B(0x48, 0x8B, 0x4D, 0xF8); // rcx = buf
            _buf.B(0x4C, 0x01, 0xE1);       // add rcx, len1
            _buf.B(0x48, 0x8B, 0x56, 0x08); // rdx = s2.ptr
            _buf.B(0x4C, 0x8B, 0x46, 0x10); // r8 = len2
            _buf.CallLabel("era_memcpy");
            // make header
            _buf.B(0x48, 0x8B, 0x4D, 0xF8); // rcx = buf
            _buf.B(0x48, 0x89, 0xFA);       // rdx = totalLen
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();

            // int64 era_str_eq(rcx = s1, rdx = s2)
            string eqSame = _buf.NewLabel("streq_same");
            string eqFalse = _buf.NewLabel("streq_false");
            string eqLoop = _buf.NewLabel("streq_loop");
            _buf.Mark("era_str_eq");
            EmitPrologue(32);
            _buf.B(0x48, 0x39, 0xD1); _buf.Jcc(0x84, eqSame); // same ptr
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, eqFalse);
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x84, eqFalse);
            _buf.B(0x4C, 0x8B, 0x41, 0x10); // r8 = s1.len
            _buf.B(0x4C, 0x3B, 0x42, 0x10); // cmp r8, s2.len
            _buf.Jcc(0x85, eqFalse);
            _buf.B(0x48, 0x8B, 0x71, 0x08); // rsi = s1.ptr
            _buf.B(0x48, 0x8B, 0x7A, 0x08); // rdi = s2.ptr
            _buf.B(0x4D, 0x85, 0xC0); _buf.Jcc(0x84, eqSame);
            _buf.Mark(eqLoop);
            _buf.B(0x8A, 0x06); // mov al, [rsi]
            _buf.B(0x3A, 0x07); // cmp al, [rdi]
            _buf.Jcc(0x85, eqFalse);
            _buf.B(0x48, 0xFF, 0xC6, 0x48, 0xFF, 0xC7); // inc rsi; inc rdi
            _buf.B(0x49, 0xFF, 0xC8); // dec r8
            _buf.Jcc(0x85, eqLoop);
            _buf.Mark(eqSame);
            _buf.MovRaxImm32(1);
            EmitEpilogue();
            _buf.Mark(eqFalse);
            _buf.B(0x31, 0xC0); // xor eax, eax
            EmitEpilogue();

            // int64 era_str_len(rcx = s)
            _buf.Mark("era_str_len");
            _buf.B(0x48, 0x8B, 0x41, 0x10, 0xC3);

            // int64 era_str_byte_at(rcx = s, rdx = idx)
            string baOob = _buf.NewLabel("ba_oob");
            _buf.Mark("era_str_byte_at");
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x8C, baOob); // idx < 0
            _buf.B(0x48, 0x3B, 0x51, 0x10); _buf.Jcc(0x8D, baOob); // idx >= len
            _buf.B(0x48, 0x8B, 0x41, 0x08); // rax = ptr
            _buf.B(0x48, 0x0F, 0xB6, 0x04, 0x10); // movzx rax, byte ptr [rax+rdx]
            _buf.B(0xC3);
            _buf.Mark(baOob);
            _buf.B(0x48, 0xC7, 0xC0, 0xFF, 0xFF, 0xFF, 0xFF, 0xC3); // mov rax, -1; ret

            // String* era_str_from_byte(rcx = code)
            _buf.Mark("era_str_from_byte");
            EmitPrologue(48);
            _buf.B(0x48, 0x89, 0xCB); // rbx = code
            _buf.MovRcxImm32(2);
            _buf.CallLabel("era_alloc");
            _buf.B(0x88, 0x18); // mov [rax], bl
            _buf.B(0x48, 0x89, 0xC1); // rcx = buf
            _buf.MovRdxImm32(1);
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();

            // String* era_str_slice(rcx = s, rdx = start, r8 = count)
            string slZero = _buf.NewLabel("sl_zero");
            string slStartOk = _buf.NewLabel("sl_sok");
            string slStartDone = _buf.NewLabel("sl_sdone");
            string slCountOk = _buf.NewLabel("sl_cok");
            _buf.Mark("era_str_slice");
            EmitPrologue(64);
            _buf.B(0x48, 0x89, 0xCB); // rbx = s
            _buf.B(0x48, 0x8B, 0x4B, 0x10); // rcx = s.len
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x8D, slStartOk);
            _buf.B(0x31, 0xD2); // xor edx, edx (start = 0 if < 0)
            _buf.Mark(slStartOk);
            _buf.B(0x48, 0x39, 0xCA); _buf.Jcc(0x8E, slStartDone); // cmp start, len
            _buf.B(0x48, 0x89, 0xCA); // start = len
            _buf.Mark(slStartDone);
            _buf.B(0x4D, 0x85, 0xC0); _buf.Jcc(0x8E, slZero); // count <= 0
            _buf.B(0x48, 0x29, 0xD1); // rcx = len - start (avail)
            _buf.B(0x49, 0x39, 0xC8); _buf.Jcc(0x8E, slCountOk); // cmp count, avail
            _buf.B(0x49, 0x89, 0xC8); // count = avail
            _buf.Mark(slCountOk);
            _buf.B(0x48, 0x89, 0xD6); // rsi = start
            _buf.B(0x4C, 0x89, 0xC7); // rdi = count
            _buf.B(0x48, 0x8D, 0x4F, 0x01); // rcx = count + 1
            _buf.CallLabel("era_alloc");
            _buf.B(0x49, 0x89, 0xC4); // mov r12, rax (buf)
            _buf.B(0x48, 0x89, 0xC1); // rcx = buf
            _buf.B(0x48, 0x8B, 0x53, 0x08); // rdx = s.ptr
            _buf.B(0x48, 0x01, 0xF2); // add rdx, start
            _buf.B(0x49, 0x89, 0xF8); // r8 = count
            _buf.CallLabel("era_memcpy");
            _buf.B(0x4C, 0x89, 0xE1); // rcx = buf
            _buf.B(0x48, 0x89, 0xFA); // rdx = count
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();
            _buf.Mark(slZero);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.EmptyStrDataOffset);
            EmitEpilogue();

            // int64 era_str_index_of(rcx = hay, rdx = needle)
            string ioZero = _buf.NewLabel("iof_zero");
            string ioNotFound = _buf.NewLabel("iof_nf");
            string ioOuter = _buf.NewLabel("iof_outer");
            string ioInner = _buf.NewLabel("iof_inner");
            string ioNext = _buf.NewLabel("iof_next");
            string ioFound = _buf.NewLabel("iof_found");
            _buf.Mark("era_str_index_of");
            EmitPrologue(48);
            _buf.B(0x4C, 0x8B, 0x42, 0x10); // r8 = needle.len
            _buf.B(0x4D, 0x85, 0xC0); _buf.Jcc(0x84, ioZero);
            _buf.B(0x4C, 0x8B, 0x49, 0x10); // r9 = hay.len
            _buf.B(0x4D, 0x29, 0xC1);       // r9 = hay.len - needle.len (maxIdx)
            _buf.Jcc(0x8C, ioNotFound);     // < 0 => not found
            _buf.B(0x48, 0x8B, 0x71, 0x08); // rsi = hay.ptr
            _buf.B(0x48, 0x8B, 0x7A, 0x08); // rdi = needle.ptr
            _buf.B(0x31, 0xDB);             // xor ebx, ebx (i = 0)
            _buf.Mark(ioOuter);
            _buf.B(0x4C, 0x39, 0xCB);       // cmp rbx, r9
            _buf.Jcc(0x8F, ioNotFound);     // i > maxIdx
            _buf.B(0x31, 0xC9);             // xor ecx, ecx (j = 0)
            _buf.Mark(ioInner);
            _buf.B(0x4C, 0x39, 0xC1);       // cmp rcx, r8 (j == needle.len)
            _buf.Jcc(0x84, ioFound);
            _buf.B(0x48, 0x8D, 0x14, 0x0B); // lea rdx, [rbx + rcx]
            _buf.B(0x8A, 0x04, 0x16);       // mov al, [rsi + rdx]
            _buf.B(0x3A, 0x04, 0x0F);       // cmp al, [rdi + rcx]
            _buf.Jcc(0x85, ioNext);
            _buf.B(0x48, 0xFF, 0xC1);       // inc rcx
            _buf.Jmp(ioInner);
            _buf.Mark(ioNext);
            _buf.B(0x48, 0xFF, 0xC3);       // inc rbx
            _buf.Jmp(ioOuter);
            _buf.Mark(ioFound);
            _buf.B(0x48, 0x89, 0xD8);       // mov rax, rbx
            EmitEpilogue();
            _buf.Mark(ioZero);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();
            _buf.Mark(ioNotFound);
            _buf.B(0x48, 0xC7, 0xC0, 0xFF, 0xFF, 0xFF, 0xFF);
            EmitEpilogue();
        }

        private void EmitNumbersAndConvert()
        {
            // String* era_int_to_str(rcx = value)
            string negCase = _buf.NewLabel("i2s_neg");
            string absReady = _buf.NewLabel("i2s_abs");
            string divLoop = _buf.NewLabel("i2s_div");
            string signDone = _buf.NewLabel("i2s_sdone");
            _buf.Mark("era_int_to_str");
            EmitPrologue(64);
            // Local temp buffer on stack [rbp-32 .. rbp-1] (32 bytes)
            _buf.B(0x48, 0x8D, 0x7D, 0xFF); // lea rdi, [rbp-1]
            _buf.B(0xC6, 0x07, 0x00);       // mov byte [rdi], 0 (NUL)
            _buf.B(0x45, 0x31, 0xE4);       // xor r12d, r12d (isNeg = 0)
            _buf.B(0x48, 0x89, 0xC8);       // mov rax, rcx
            _buf.B(0x48, 0x85, 0xC0);       // test rax, rax
            _buf.Jcc(0x8C, negCase);        // < 0
            _buf.Jmp(absReady);
            _buf.Mark(negCase);
            _buf.B(0x41, 0xB4, 0x01);       // mov r12b, 1
            _buf.B(0x48, 0xF7, 0xD8);       // neg rax (works for Int64.MinValue in unsigned div!)
            _buf.Mark(absReady);
            _buf.B(0x49, 0xC7, 0xC2, 10, 0, 0, 0); // mov r10, 10
            _buf.B(0x31, 0xF6);             // xor esi, esi (len = 0)
            _buf.Mark(divLoop);
            _buf.B(0x31, 0xD2);             // xor edx, edx
            _buf.B(0x49, 0xF7, 0xF2);       // div r10 (unsigned rdx:rax / 10 -> rax=q, rdx=rem)
            _buf.B(0x80, 0xC2, 0x30);       // add dl, '0'
            _buf.B(0x48, 0xFF, 0xCF);       // dec rdi
            _buf.B(0x88, 0x17);             // mov [rdi], dl
            _buf.B(0x48, 0xFF, 0xC6);       // inc rsi
            _buf.B(0x48, 0x85, 0xC0);       // test rax, rax
            _buf.Jcc(0x85, divLoop);
            _buf.B(0x45, 0x85, 0xE4);       // test r12d, r12d
            _buf.Jcc(0x84, signDone);
            _buf.B(0x48, 0xFF, 0xCF);       // dec rdi
            _buf.B(0xC6, 0x07, 0x2D);       // mov byte [rdi], '-'
            _buf.B(0x48, 0xFF, 0xC6);       // inc rsi
            _buf.Mark(signDone);
            _buf.B(0x48, 0x89, 0xFB);       // rbx = start ptr (rdi)
            _buf.B(0x48, 0x8D, 0x4E, 0x01); // rcx = len + 1
            _buf.CallLabel("era_alloc");
            _buf.B(0x49, 0x89, 0xC4);       // r12 = heap buf
            _buf.B(0x48, 0x89, 0xC1);       // rcx = heap buf
            _buf.B(0x48, 0x89, 0xFA);       // rdx = rdi
            _buf.B(0x49, 0x89, 0xF0);       // r8 = rsi (len)
            _buf.CallLabel("era_memcpy");
            _buf.B(0x4C, 0x89, 0xE1);       // rcx = heap buf
            _buf.B(0x48, 0x89, 0xF2);       // rdx = rsi
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();

            // String* era_bool_to_str(rcx = b)
            string bFalse = _buf.NewLabel("b2s_f");
            _buf.Mark("era_bool_to_str");
            _buf.B(0x48, 0x85, 0xC9);
            _buf.Jcc(0x84, bFalse);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.TrueStrDataOffset);
            _buf.B(0xC3);
            _buf.Mark(bFalse);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.FalseStrDataOffset);
            _buf.B(0xC3);

            // int64 era_str_to_int(rcx = str)
            string s2iWs = _buf.NewLabel("s2i_ws");
            string s2iSignDone = _buf.NewLabel("s2i_sd");
            string s2iCheckPlus = _buf.NewLabel("s2i_cp");
            string s2iLoop = _buf.NewLabel("s2i_loop");
            string s2iDone = _buf.NewLabel("s2i_done");
            string s2iNull = _buf.NewLabel("s2i_null");
            _buf.Mark("era_str_to_int");
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, s2iNull);
            _buf.B(0x48, 0x8B, 0x51, 0x10); // rdx = len
            _buf.B(0x48, 0x8B, 0x49, 0x08); // rcx = ptr
            _buf.B(0x4D, 0x31, 0xC0);       // r8 = idx (0)
            _buf.B(0x31, 0xC0);             // rax = acc (0)
            _buf.B(0x45, 0x31, 0xC9);       // r9 = neg (0)
            _buf.Mark(s2iWs);
            _buf.B(0x49, 0x39, 0xD0); _buf.Jcc(0x8D, s2iDone);
            _buf.B(0x42, 0x0F, 0xB6, 0x1C, 0x01); // movzx r11d/ebx -> let's use r10b: 46 0F B6 14 01
            _buf.Code.RemoveRange(_buf.Code.Count - 5, 5);
            _buf.B(0x46, 0x0F, 0xB6, 0x14, 0x01); // movzx r10d, byte [rcx + r8]
            _buf.B(0x41, 0x83, 0xFA, 0x20); _buf.Jcc(0x84, s2iCheckPlus); // wait: inc and loop if space
            _buf.Code.RemoveRange(_buf.Code.Count - 6, 6);
            string s2iAdvWs = _buf.NewLabel("s2i_advws");
            _buf.B(0x41, 0x83, 0xFA, 0x20); _buf.Jcc(0x84, s2iAdvWs);
            _buf.B(0x41, 0x83, 0xFA, 0x09); _buf.Jcc(0x84, s2iAdvWs);
            _buf.Jmp(s2iCheckPlus);
            _buf.Mark(s2iAdvWs);
            _buf.B(0x49, 0xFF, 0xC0);
            _buf.Jmp(s2iWs);
            _buf.Mark(s2iCheckPlus);
            _buf.B(0x41, 0x83, 0xFA, 0x2D); // '-'
            string s2iNotMinus = _buf.NewLabel("s2i_nm");
            _buf.Jcc(0x85, s2iNotMinus);
            _buf.B(0x41, 0xB1, 0x01); // r9b = 1
            _buf.B(0x49, 0xFF, 0xC0); // inc r8
            _buf.Jmp(s2iSignDone);
            _buf.Mark(s2iNotMinus);
            _buf.B(0x41, 0x83, 0xFA, 0x2B); // '+'
            _buf.Jcc(0x85, s2iSignDone);
            _buf.B(0x49, 0xFF, 0xC0);
            _buf.Mark(s2iSignDone);
            _buf.Mark(s2iLoop);
            _buf.B(0x49, 0x39, 0xD0); _buf.Jcc(0x8D, s2iDone);
            _buf.B(0x46, 0x0F, 0xB6, 0x14, 0x01); // movzx r10d, byte [rcx + r8]
            _buf.B(0x41, 0x83, 0xEA, 0x30);       // sub r10d, '0'
            _buf.B(0x41, 0x83, 0xFA, 0x09);       // cmp r10d, 9
            _buf.Jcc(0x87, s2iDone);              // ja done (unsigned check handles < 0 and > 9!)
            _buf.B(0x48, 0x6B, 0xC0, 10);         // imul rax, rax, 10
            _buf.B(0x4C, 0x01, 0xD0);             // add rax, r10
            _buf.B(0x49, 0xFF, 0xC0);             // inc r8
            _buf.Jmp(s2iLoop);
            _buf.Mark(s2iDone);
            _buf.B(0x45, 0x85, 0xC9);
            string s2iRet = _buf.NewLabel("s2i_ret");
            _buf.Jcc(0x84, s2iRet);
            _buf.B(0x48, 0xF7, 0xD8); // neg rax
            _buf.Mark(s2iRet);
            _buf.B(0xC3);
            _buf.Mark(s2iNull);
            _buf.B(0x31, 0xC0, 0xC3);
        }

        private void EmitLists()
        {
            // List layout: [+0=4 | +8=itemsPtr | +16=len | +24=cap | +32=elemTypeId]
            // List* era_list_new(rcx = elemTypeId)
            _buf.Mark("era_list_new");
            EmitPrologue(48);
            _buf.B(0x48, 0x89, 0xCB); // rbx = elemTypeId
            _buf.MovRcxImm32(40);
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0xC7, 0x00, 0x04, 0x00, 0x00, 0x00); // TypeId = 4
            _buf.B(0x48, 0x89, 0x58, 0x20); // [rax+32] = elemTypeId
            EmitEpilogue();

            // int64 era_list_add(rcx = list, rdx = val)
            string addAppend = _buf.NewLabel("ladd_app");
            string addFirst = _buf.NewLabel("ladd_first");
            string addGrow = _buf.NewLabel("ladd_grow");
            string addStored = _buf.NewLabel("ladd_stored");
            _buf.Mark("era_list_add");
            EmitPrologue(48);
            _buf.B(0x48, 0x89, 0xCB); // rbx = list
            _buf.B(0x48, 0x89, 0xD6); // rsi = val
            _buf.B(0x48, 0x8B, 0x43, 0x10); // rax = len
            _buf.B(0x48, 0x3B, 0x43, 0x18); // cmp rax, cap
            _buf.Jcc(0x8C, addAppend);      // len < cap
            _buf.B(0x48, 0x8B, 0x7B, 0x18); // rdi = cap
            _buf.B(0x48, 0x85, 0xFF);
            _buf.Jcc(0x84, addFirst);
            _buf.B(0x48, 0xD1, 0xE7);       // cap *= 2
            _buf.Jmp(addGrow);
            _buf.Mark(addFirst);
            _buf.B(0x48, 0xC7, 0xC7, 8, 0, 0, 0); // cap = 8
            _buf.Mark(addGrow);
            _buf.B(0x48, 0x8B, 0x4B, 0x08); // rcx = itemsPtr
            _buf.B(0x48, 0x85, 0xC9);
            string allocNew = _buf.NewLabel("ladd_allocnew");
            _buf.Jcc(0x84, allocNew);
            _buf.B(0x48, 0x8D, 0x14, 0xFD, 0, 0, 0, 0); // lea rdx, [rdi*8]
            _buf.CallLabel("era_realloc");
            _buf.Jmp(addStored);
            _buf.Mark(allocNew);
            _buf.B(0x48, 0x8D, 0x0C, 0xFD, 0, 0, 0, 0); // lea rcx, [rdi*8]
            _buf.CallLabel("era_alloc");
            _buf.Mark(addStored);
            _buf.B(0x48, 0x89, 0x43, 0x08); // [rbx+8] = itemsPtr
            _buf.B(0x48, 0x89, 0x7B, 0x18); // [rbx+24] = newCap
            _buf.Mark(addAppend);
            _buf.B(0x48, 0x8B, 0x43, 0x10); // rax = len
            _buf.B(0x48, 0x8B, 0x4B, 0x08); // rcx = itemsPtr
            _buf.B(0x48, 0x89, 0x34, 0xC1); // mov [rcx + rax*8], rsi
            _buf.B(0x48, 0xFF, 0xC0);       // inc rax
            _buf.B(0x48, 0x89, 0x43, 0x10); // [rbx+16] = newLen
            EmitEpilogue();

            // int64 era_list_get(rcx = list, rdx = idx)
            string getOob = _buf.NewLabel("lget_oob");
            _buf.Mark("era_list_get");
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x8C, getOob);
            _buf.B(0x48, 0x3B, 0x51, 0x10); _buf.Jcc(0x8D, getOob);
            _buf.B(0x48, 0x8B, 0x41, 0x08); // itemsPtr
            _buf.B(0x48, 0x8B, 0x04, 0xD0); // rax = itemsPtr[idx]
            _buf.B(0xC3);
            _buf.Mark(getOob);
            _buf.MovRcxImm32(3);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
            _buf.B(0x0F, 0x0B);

            // int64 era_list_set(rcx = list, rdx = idx, r8 = val)
            string setOob = _buf.NewLabel("lset_oob");
            _buf.Mark("era_list_set");
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x8C, setOob);
            _buf.B(0x48, 0x3B, 0x51, 0x10); _buf.Jcc(0x8D, setOob);
            _buf.B(0x48, 0x8B, 0x41, 0x08); // itemsPtr
            _buf.B(0x4C, 0x89, 0x04, 0xD0); // itemsPtr[idx] = r8
            _buf.B(0x4C, 0x89, 0xC0);       // return r8
            _buf.B(0xC3);
            _buf.Mark(setOob);
            _buf.MovRcxImm32(3);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
            _buf.B(0x0F, 0x0B);

            // int64 era_list_len(rcx = list)
            _buf.Mark("era_list_len");
            _buf.B(0x48, 0x8B, 0x41, 0x10, 0xC3);
        }

        private void EmitIoAndPrint()
        {
            // void era_write_raw(rcx = ptr, rdx = len)
            string wrDone = _buf.NewLabel("wr_done");
            _buf.Mark("era_write_raw");
            EmitPrologue(64);
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x8E, wrDone);
            _buf.B(0x48, 0x89, 0xCB);       // rbx = ptr
            _buf.B(0x4C, 0x89, 0xD0);       // nop -> mov r8d, edx: 41 89 D0
            _buf.Code.RemoveRange(_buf.Code.Count - 3, 3);
            _buf.B(0x41, 0x89, 0xD0);       // r8d = len
            _buf.B(0x48, 0x89, 0xDA);       // rdx = ptr
            _buf.MovRegMemData64(1, _layout.StdOutOffset); // rcx = stdout
            _buf.B(0x4C, 0x8D, 0x4D, 0xF8); // r9 = &written ([rbp-8])
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x20, 0, 0, 0, 0); // [rsp+32] = null
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "WriteFile"));
            _buf.Mark(wrDone);
            EmitEpilogue();

            // int64 era_io_write_str(rcx = str)
            string wsNull = _buf.NewLabel("ws_null");
            _buf.Mark("era_io_write_str");
            EmitPrologue(48);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, wsNull);
            _buf.B(0x48, 0x8B, 0x51, 0x10); // rdx = str.len
            _buf.B(0x48, 0x8B, 0x49, 0x08); // rcx = str.ptr
            _buf.CallLabel("era_write_raw");
            _buf.Mark(wsNull);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();

            // void era_print_str(rcx = str)
            string psNull = _buf.NewLabel("ps_null");
            string psNewline = _buf.NewLabel("ps_nl");
            _buf.Mark("era_print_str");
            EmitPrologue(48);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, psNull);
            _buf.CallLabel("era_io_write_str");
            _buf.Jmp(psNewline);
            _buf.Mark(psNull);
            _buf.LeaRegSection(1, FixupSection.Data, _layout.NullStrDataOffset);
            _buf.CallLabel("era_io_write_str");
            _buf.Mark(psNewline);
            _buf.LeaRegSection(1, FixupSection.Rdata, _layout.CrlfRdataOffset);
            _buf.MovRdxImm32(2);
            _buf.CallLabel("era_write_raw");
            EmitEpilogue();

            // void era_print_i64(rcx = val)
            _buf.Mark("era_print_i64");
            EmitPrologue(48);
            _buf.CallLabel("era_int_to_str");
            _buf.B(0x48, 0x89, 0xC1);
            _buf.CallLabel("era_print_str");
            EmitEpilogue();

            // void era_print_bool(rcx = val)
            _buf.Mark("era_print_bool");
            EmitPrologue(48);
            _buf.CallLabel("era_bool_to_str");
            _buf.B(0x48, 0x89, 0xC1);
            _buf.CallLabel("era_print_str");
            EmitEpilogue();

            // void era_print_obj(rcx = obj) -> prints type name + fields using loaded TypeMetadata!
            string poNull = _buf.NewLabel("po_null");
            string poLoop = _buf.NewLabel("po_loop");
            string poEnd = _buf.NewLabel("po_end");
            _buf.Mark("era_print_obj");
            EmitPrologue(64);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, poNull);
            _buf.B(0x48, 0x89, 0xCB);       // rbx = obj
            _buf.B(0x48, 0x8B, 0x0B);       // rcx = typeId
            _buf.CallLabel("era_find_type_by_id");
            _buf.B(0x48, 0x85, 0xC0); _buf.Jcc(0x84, poNull);
            _buf.B(0x48, 0x89, 0xC6);       // rsi = TypeEntry*
            _buf.B(0x8B, 0x4E, 0x04);       // ecx = NameStrIdx
            _buf.CallLabel("era_get_const_str");
            _buf.B(0x48, 0x89, 0xC1);
            _buf.CallLabel("era_io_write_str");
            // Write " {"
            int openBrace = _buf.AddRdataUtf8Z(" { ");
            _buf.LeaRegSection(1, FixupSection.Rdata, openBrace);
            _buf.MovRdxImm32(3);
            _buf.CallLabel("era_write_raw");

            _buf.B(0x44, 0x8B, 0x66, 0x14); // r12d = FieldCount ([rsi+20])
            _buf.B(0x31, 0xFF);             // edi = 0 (fieldIdx)
            int commaSep = _buf.AddRdataUtf8Z(", ");
            int colonSep = _buf.AddRdataUtf8Z(": ");
            _buf.Mark(poLoop);
            _buf.B(0x44, 0x39, 0xE7); _buf.Jcc(0x8D, poEnd); // cmp edi, r12d
            _buf.B(0x85, 0xFF);
            string poNoComma = _buf.NewLabel("po_noc");
            _buf.Jcc(0x84, poNoComma);
            _buf.LeaRegSection(1, FixupSection.Rdata, commaSep);
            _buf.MovRdxImm32(2);
            _buf.CallLabel("era_write_raw");
            _buf.Mark(poNoComma);
            // FieldEntry ptr = TypeTablePtr + entry.FieldsOffset + edi * 12
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x8B, 0x4E, 0x18);       // ecx = FieldsOffset ([rsi+24])
            _buf.B(0x48, 0x01, 0xC8);       // rax = FieldsBase
            _buf.B(0x6B, 0xD7, 12);         // edx = edi * 12
            _buf.B(0x48, 0x01, 0xD0);       // rax = FieldEntry*
            _buf.B(0x48, 0x89, 0x45, 0xF8); // save FieldEntry* in [rbp-8]
            _buf.B(0x8B, 0x08);             // ecx = NameStrIdx
            _buf.CallLabel("era_get_const_str");
            _buf.B(0x48, 0x89, 0xC1);
            _buf.CallLabel("era_io_write_str");
            _buf.LeaRegSection(1, FixupSection.Rdata, colonSep);
            _buf.MovRdxImm32(2);
            _buf.CallLabel("era_write_raw");

            // Read field value: [rbx + 8 + edi*8]
            _buf.B(0x48, 0x8B, 0x45, 0xF8); // rax = FieldEntry*
            _buf.B(0x8B, 0x50, 0x04);       // edx = FieldTypeId
            _buf.B(0x48, 0x8B, 0x4C, 0xFB, 0x08); // rcx = [rbx + rdi*8 + 8]
            string fStr = _buf.NewLabel("po_fstr");
            string fBool = _buf.NewLabel("po_fbool");
            string fNext = _buf.NewLabel("po_fnext");
            _buf.B(0x83, 0xFA, 0x02); _buf.Jcc(0x84, fStr);
            _buf.B(0x83, 0xFA, 0x03); _buf.Jcc(0x84, fBool);
            _buf.B(0x83, 0xFA, 0x01);
            string fObj = _buf.NewLabel("po_fobj");
            _buf.Jcc(0x85, fObj);
            _buf.CallLabel("era_int_to_str");
            _buf.B(0x48, 0x89, 0xC1);
            _buf.CallLabel("era_io_write_str");
            _buf.Jmp(fNext);
            _buf.Mark(fBool);
            _buf.CallLabel("era_bool_to_str");
            _buf.B(0x48, 0x89, 0xC1);
            _buf.CallLabel("era_io_write_str");
            _buf.Jmp(fNext);
            _buf.Mark(fStr);
            _buf.CallLabel("era_io_write_str");
            _buf.Jmp(fNext);
            _buf.Mark(fObj);
            int objTag = _buf.AddRdataUtf8Z("<object>");
            _buf.LeaRegSection(1, FixupSection.Rdata, objTag);
            _buf.MovRdxImm32(8);
            _buf.CallLabel("era_write_raw");
            _buf.Mark(fNext);
            _buf.B(0xFF, 0xC7); // inc edi
            _buf.Jmp(poLoop);

            _buf.Mark(poEnd);
            int closeBrace = _buf.AddRdataUtf8Z(" }\r\n");
            _buf.LeaRegSection(1, FixupSection.Rdata, closeBrace);
            _buf.MovRdxImm32(4);
            _buf.CallLabel("era_write_raw");
            EmitEpilogue();
            _buf.Mark(poNull);
            _buf.LeaRegSection(1, FixupSection.Data, _layout.NullStrDataOffset);
            _buf.CallLabel("era_print_str");
            EmitEpilogue();

            // int64 era_io_read_byte()
            string rbEof = _buf.NewLabel("rb_eof");
            _buf.Mark("era_io_read_byte");
            EmitPrologue(48);
            _buf.MovRegMemData64(1, _layout.StdInOffset); // rcx = stdin
            _buf.B(0x48, 0x8D, 0x55, 0xF8);               // rdx = &ch ([rbp-8])
            _buf.MovR8Imm32(1);                           // r8 = 1
            _buf.B(0x4C, 0x8D, 0x4D, 0xF0);               // r9 = &read ([rbp-16])
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x20, 0, 0, 0, 0);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ReadFile"));
            _buf.B(0x85, 0xC0); _buf.Jcc(0x84, rbEof);
            _buf.B(0x83, 0x7D, 0xF0, 0x00); _buf.Jcc(0x84, rbEof);
            _buf.B(0x48, 0x0F, 0xB6, 0x45, 0xF8);
            EmitEpilogue();
            _buf.Mark(rbEof);
            _buf.B(0x48, 0xC7, 0xC0, 0xFF, 0xFF, 0xFF, 0xFF);
            EmitEpilogue();

            // int64 era_io_write_byte(rcx = byteVal)
            _buf.Mark("era_io_write_byte");
            EmitPrologue(48);
            _buf.B(0x88, 0x4D, 0xF8);       // [rbp-8] = cl
            _buf.B(0x48, 0x8D, 0x4D, 0xF8); // rcx = &byte
            _buf.MovRdxImm32(1);
            _buf.CallLabel("era_write_raw");
            _buf.B(0x31, 0xC0);
            EmitEpilogue();
        }

        private void EmitSystemAndFiles()
        {
            // void era_system_exit(rcx = code)
            _buf.Mark("era_system_exit");
            _buf.B(0x48, 0x83, 0xEC, 0x28);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ExitProcess"));
            _buf.B(0x0F, 0x0B);

            // int64 era_clock_micros()
            _buf.Mark("era_clock_micros");
            EmitPrologue(48);
            _buf.B(0x48, 0x8D, 0x4D, 0xF8); // &qpc
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "QueryPerformanceCounter"));
            _buf.B(0x48, 0x8D, 0x4D, 0xF0); // &qpf
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "QueryPerformanceFrequency"));
            // (qpc / qpf) * 1_000_000 + ((qpc % qpf) * 1_000_000) / qpf
            _buf.B(0x48, 0x8B, 0x45, 0xF8); // rax = qpc
            _buf.B(0x48, 0x8B, 0x4D, 0xF0); // rcx = qpf
            _buf.B(0x31, 0xD2);             // xor edx, edx
            _buf.B(0x48, 0xF7, 0xF1);       // div rcx (rax = sec, rdx = rem)
            _buf.B(0x48, 0x69, 0xC0, 0x40, 0x42, 0x0F, 0x00); // imul rax, 1000000
            _buf.B(0x48, 0x89, 0xC3);       // rbx = sec*1000000
            _buf.B(0x48, 0x69, 0xC2, 0x40, 0x42, 0x0F, 0x00); // imul rax, rdx, 1000000
            _buf.B(0x31, 0xD2);
            _buf.B(0x48, 0xF7, 0xF1);       // div rcx
            _buf.B(0x48, 0x01, 0xD8);       // add rax, rbx
            EmitEpilogue();

            // bool era_file_exists(rcx = pathStr)
            string feNo = _buf.NewLabel("fe_no");
            _buf.Mark("era_file_exists");
            EmitPrologue(48);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, feNo);
            _buf.B(0x48, 0x8B, 0x49, 0x08); // rcx = pathStr.ptr
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetFileAttributesA"));
            _buf.B(0x83, 0xF8, 0xFF);       // cmp eax, -1
            _buf.Jcc(0x84, feNo);
            _buf.MovRaxImm32(1);
            EmitEpilogue();
            _buf.Mark(feNo);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();

            // String* era_read_file_text(rcx = pathStr)
            string rfEmpty = _buf.NewLabel("rf_empty");
            _buf.Mark("era_read_file_text");
            EmitPrologue(80);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, rfEmpty);
            _buf.B(0x48, 0x8B, 0x49, 0x08); // rcx = lpFileName
            _buf.B(0xBA, 0x00, 0x00, 0x00, 0x80); // edx = GENERIC_READ
            _buf.MovR8Imm32(1); // FILE_SHARE_READ
            _buf.B(0x45, 0x31, 0xC9); // r9d = 0
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x20, 3, 0, 0, 0);    // OPEN_EXISTING
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x28, 0x80, 0, 0, 0); // FILE_ATTRIBUTE_NORMAL
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x30, 0, 0, 0, 0);    // hTemplate = 0
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "CreateFileA"));
            _buf.B(0x48, 0x83, 0xF8, 0xFF); // INVALID_HANDLE_VALUE (-1)
            _buf.Jcc(0x84, rfEmpty);
            _buf.B(0x48, 0x89, 0xC3); // rbx = hFile
            _buf.B(0x48, 0x89, 0xD9); // rcx = hFile
            _buf.B(0x48, 0x8D, 0x55, 0xF8); // rdx = &fileSize ([rbp-8])
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetFileSizeEx"));
            _buf.B(0x48, 0x8B, 0x75, 0xF8); // rsi = fileSize
            _buf.B(0x48, 0x8D, 0x4E, 0x01); // rcx = fileSize + 1
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0xC7); // rdi = buf
            _buf.B(0x48, 0x89, 0xD9); // rcx = hFile
            _buf.B(0x48, 0x89, 0xFA); // rdx = buf
            _buf.B(0x41, 0x89, 0xF0); // r8d = fileSize
            _buf.B(0x4C, 0x8D, 0x4D, 0xF0); // r9 = &bytesRead
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x20, 0, 0, 0, 0);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "ReadFile"));
            _buf.B(0x48, 0x89, 0xD9); // rcx = hFile
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "CloseHandle"));
            _buf.B(0x48, 0x89, 0xF9); // rcx = buf
            _buf.B(0x48, 0x8B, 0x55, 0xF0); // rdx = bytesRead
            _buf.B(0x89, 0xD2);             // zero-extend 32-bit bytesRead
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();
            _buf.Mark(rfEmpty);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.EmptyStrDataOffset);
            EmitEpilogue();

            // int64 era_write_file_bytes(rcx = pathStr, rdx = byteList)
            string wbFail = _buf.NewLabel("wb_fail");
            string wbLoop = _buf.NewLabel("wb_loop");
            string wbWrite = _buf.NewLabel("wb_write");
            _buf.Mark("era_write_file_bytes");
            EmitPrologue(80);
            _buf.B(0x48, 0x89, 0xCB); // rbx = pathStr
            _buf.B(0x48, 0x89, 0xD6); // rsi = byteList
            _buf.B(0x4C, 0x8B, 0x66, 0x10); // r12 = list.len
            _buf.B(0x4C, 0x89, 0xE1); // rcx = len
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0xC7); // rdi = byte buf
            _buf.B(0x48, 0x8B, 0x56, 0x08); // rdx = list.itemsPtr
            _buf.B(0x31, 0xC9); // rcx = 0 (idx)
            _buf.Mark(wbLoop);
            _buf.B(0x4C, 0x39, 0xE1); _buf.Jcc(0x8D, wbWrite);
            _buf.B(0x8A, 0x04, 0xCA); // mov al, byte [rdx + rcx*8]
            _buf.B(0x88, 0x04, 0x0F); // mov [rdi + rcx], al
            _buf.B(0x48, 0xFF, 0xC1);
            _buf.Jmp(wbLoop);
            _buf.Mark(wbWrite);
            _buf.B(0x48, 0x8B, 0x4B, 0x08); // rcx = pathStr.ptr
            _buf.B(0xBA, 0x00, 0x00, 0x00, 0x40); // edx = GENERIC_WRITE
            _buf.B(0x45, 0x31, 0xC0); // r8d = 0
            _buf.B(0x45, 0x31, 0xC9); // r9d = 0
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x20, 2, 0, 0, 0);    // CREATE_ALWAYS
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x28, 0x80, 0, 0, 0); // FILE_ATTRIBUTE_NORMAL
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x30, 0, 0, 0, 0);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "CreateFileA"));
            _buf.B(0x48, 0x83, 0xF8, 0xFF); _buf.Jcc(0x84, wbFail);
            _buf.B(0x48, 0x89, 0xC6); // rsi = hFile
            _buf.B(0x48, 0x89, 0xF1); // rcx = hFile
            _buf.B(0x48, 0x89, 0xFA); // rdx = byte buf
            _buf.B(0x45, 0x89, 0xE0); // r8d = len
            _buf.B(0x4C, 0x8D, 0x4D, 0xF8); // r9 = &written
            _buf.B(0x48, 0xC7, 0x44, 0x24, 0x20, 0, 0, 0, 0);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "WriteFile"));
            _buf.B(0x48, 0x89, 0xF1); // rcx = hFile
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "CloseHandle"));
            _buf.MovRaxImm32(1);
            EmitEpilogue();
            _buf.Mark(wbFail);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();

            // String* era_get_env(rcx = nameStr)
            string geEmpty = _buf.NewLabel("ge_empty");
            _buf.Mark("era_get_env");
            EmitPrologue(48);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, geEmpty);
            _buf.B(0x48, 0x8B, 0x59, 0x08); // rbx = nameStr.ptr
            _buf.MovRcxImm32(4096);
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0xC6); // rsi = buf
            _buf.B(0x48, 0x89, 0xD9); // rcx = namePtr
            _buf.B(0x48, 0x89, 0xF2); // rdx = buf
            _buf.MovR8Imm32(4096);
            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetEnvironmentVariableA"));
            _buf.B(0x85, 0xC0); _buf.Jcc(0x84, geEmpty);
            _buf.B(0x89, 0xC2); // edx = len
            _buf.B(0x48, 0x89, 0xF1); // rcx = buf
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();
            _buf.Mark(geEmpty);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.EmptyStrDataOffset);
            EmitEpilogue();

            // Command line args parser: era_ensure_args() -> List<String> (skips argv[0])
            EmitCommandLineParser();
        }

        private void EmitCommandLineParser()
        {
            string ready = _buf.NewLabel("args_ready");
            string loop = _buf.NewLabel("args_loop");
            string skipWs = _buf.NewLabel("args_skipws");
            string done = _buf.NewLabel("args_done");
            string quoted = _buf.NewLabel("args_q");
            string unquoted = _buf.NewLabel("args_uq");
            string uqLoop = _buf.NewLabel("args_uql");
            string qLoop = _buf.NewLabel("args_ql");
            string addArg = _buf.NewLabel("args_add");

            _buf.Mark("era_ensure_args");
            EmitPrologue(48);
            _buf.MovRegMemData64(0, _layout.CmdArgsListOffset);
            _buf.B(0x48, 0x85, 0xC0); _buf.Jcc(0x85, ready);

            _buf.MovRcxImm32(2); // List<String>
            _buf.CallLabel("era_list_new");
            _buf.B(0x48, 0x89, 0xC3); // rbx = list
            _buf.MovMemData64Reg(_layout.CmdArgsListOffset, 3);

            _buf.RipCallIat(_imports.IatOffsetOf("KERNEL32.dll", "GetCommandLineA"));
            _buf.B(0x48, 0x89, 0xC6); // rsi = cmdline ptr
            _buf.B(0x45, 0x31, 0xE4); // r12d = argIndex = 0

            _buf.Mark(loop);
            _buf.Mark(skipWs);
            _buf.B(0x8A, 0x06); // mov al, [rsi]
            _buf.B(0x84, 0xC0); _buf.Jcc(0x84, done);
            _buf.B(0x3C, 0x20);
            string notWs = _buf.NewLabel("args_notws");
            _buf.Jcc(0x8F, notWs); // > ' '
            _buf.B(0x48, 0xFF, 0xC6);
            _buf.Jmp(skipWs);

            _buf.Mark(notWs);
            _buf.B(0x3C, 0x22); // '"'
            _buf.Jcc(0x84, quoted);

            // unquoted
            _buf.B(0x48, 0x89, 0xF7); // rdi = start
            _buf.Mark(uqLoop);
            _buf.B(0x8A, 0x06);
            _buf.B(0x84, 0xC0); _buf.Jcc(0x84, unquoted);
            _buf.B(0x3C, 0x20); _buf.Jcc(0x8E, unquoted);
            _buf.B(0x48, 0xFF, 0xC6);
            _buf.Jmp(uqLoop);
            _buf.Mark(unquoted);
            _buf.B(0x48, 0x89, 0xF2); // rdx = end
            _buf.B(0x48, 0x29, 0xFA); // rdx = end - start (len)
            _buf.Jmp(addArg);

            _buf.Mark(quoted);
            _buf.B(0x48, 0xFF, 0xC6); // skip '"'
            _buf.B(0x48, 0x89, 0xF7); // rdi = start
            _buf.Mark(qLoop);
            _buf.B(0x8A, 0x06);
            _buf.B(0x84, 0xC0);
            string qDone = _buf.NewLabel("args_qdone");
            _buf.Jcc(0x84, qDone);
            _buf.B(0x3C, 0x22);
            string qAdv = _buf.NewLabel("args_qadv");
            _buf.Jcc(0x85, qAdv);
            _buf.B(0x48, 0x89, 0xF2); // rdx = end
            _buf.B(0x48, 0x29, 0xFA); // len
            _buf.B(0x48, 0xFF, 0xC6); // skip closing '"'
            _buf.Jmp(addArg);
            _buf.Mark(qAdv);
            _buf.B(0x48, 0xFF, 0xC6);
            _buf.Jmp(qLoop);
            _buf.Mark(qDone);
            _buf.B(0x48, 0x89, 0xF2);
            _buf.B(0x48, 0x29, 0xFA);

            _buf.Mark(addArg);
            // Skip argv[0]
            _buf.B(0x45, 0x85, 0xE4);
            string skipArg0 = _buf.NewLabel("args_skip0");
            _buf.Jcc(0x84, skipArg0);
            _buf.B(0x48, 0x89, 0x55, 0xF8); // save len
            _buf.B(0x48, 0x8D, 0x4A, 0x01); // len+1
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0x45, 0xF0); // save buf
            _buf.B(0x48, 0x89, 0xC1);       // dst
            _buf.B(0x48, 0x89, 0xFA);       // src = rdi
            _buf.B(0x4C, 0x8B, 0x45, 0xF8); // len
            _buf.CallLabel("era_memcpy");
            _buf.B(0x48, 0x8B, 0x4D, 0xF0);
            _buf.B(0x48, 0x8B, 0x55, 0xF8);
            _buf.CallLabel("era_str_from_parts");
            _buf.B(0x48, 0x89, 0xD9); // rcx = list
            _buf.B(0x48, 0x89, 0xC2); // rdx = String*
            _buf.CallLabel("era_list_add");
            _buf.Mark(skipArg0);
            _buf.B(0x41, 0xFF, 0xC4); // inc r12d
            _buf.Jmp(loop);

            _buf.Mark(done);
            _buf.B(0x48, 0x89, 0xD8);
            _buf.Mark(ready);
            EmitEpilogue();

            _buf.Mark("era_arg_count");
            EmitPrologue(32);
            _buf.CallLabel("era_ensure_args");
            _buf.B(0x48, 0x8B, 0x40, 0x10);
            EmitEpilogue();

            _buf.Mark("era_arg_get");
            EmitPrologue(32);
            _buf.B(0x48, 0x89, 0xCB); // rbx = idx
            _buf.CallLabel("era_ensure_args");
            _buf.B(0x48, 0x89, 0xC1); // rcx = list
            _buf.B(0x48, 0x89, 0xDA); // rdx = idx
            _buf.CallLabel("era_list_get");
            EmitEpilogue();
        }

        private void EmitTypeReflection()
        {
            // String* era_get_const_str(rcx = strIdx)
            string gsOk = _buf.NewLabel("gs_ok");
            _buf.Mark("era_get_const_str");
            _buf.B(0x85, 0xC9); _buf.Jcc(0x8D, gsOk);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.EmptyStrDataOffset);
            _buf.B(0xC3);
            _buf.Mark(gsOk);
            _buf.MovRegMemData64(0, _layout.ConstStrTablePtrOffset);
            _buf.B(0x48, 0x6B, 0xC9, 24); // imul rcx, rcx, 24
            _buf.B(0x48, 0x01, 0xC8);     // add rax, rcx
            _buf.B(0xC3);

            // TypeEntry* era_type_entry_at(rcx = typeIdx)
            string teBad = _buf.NewLabel("te_bad");
            _buf.Mark("era_type_entry_at");
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x8C, teBad);
            _buf.B(0x3B, 0x08); _buf.Jcc(0x8D, teBad); // cmp ecx, [rax]
            _buf.B(0x48, 0x6B, 0xC9, 40);
            _buf.B(0x48, 0x8D, 0x44, 0x08, 0x04); // lea rax, [rax + rcx + 4]
            _buf.B(0xC3);
            _buf.Mark(teBad);
            _buf.B(0x31, 0xC0, 0xC3);

            // TypeEntry* era_find_type_by_id(rcx = typeId)
            string ftLoop = _buf.NewLabel("ft_loop");
            string ftNot = _buf.NewLabel("ft_not");
            _buf.Mark("era_find_type_by_id");
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x44, 0x8B, 0x00);       // r8d = count
            _buf.B(0x48, 0x83, 0xC0, 0x04); // rax = first entry
            _buf.Mark(ftLoop);
            _buf.B(0x45, 0x85, 0xC0); _buf.Jcc(0x84, ftNot);
            _buf.B(0x39, 0x08); // cmp [rax], ecx
            string ftFound = _buf.NewLabel("ft_found");
            _buf.Jcc(0x84, ftFound);
            _buf.B(0x48, 0x83, 0xC0, 40);
            _buf.B(0x41, 0xFF, 0xC8);
            _buf.Jmp(ftLoop);
            _buf.Mark(ftFound);
            _buf.B(0xC3);
            _buf.Mark(ftNot);
            _buf.B(0x31, 0xC0, 0xC3);

            // int64 era_type_count()
            _buf.Mark("era_type_count");
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x8B, 0x00, 0xC3); // mov eax, [rax]; ret

            // String* era_type_name(rcx = typeIdx)
            _buf.Mark("era_type_name");
            EmitPrologue(32);
            _buf.CallLabel("era_type_entry_at");
            _buf.B(0x48, 0x63, 0x48, 0x04); // movsxd rcx, [rax+4] (NameStrIdx)
            _buf.CallLabel("era_get_const_str");
            EmitEpilogue();

            // bool era_type_is_service(rcx = typeIdx)
            _buf.Mark("era_type_is_service");
            EmitPrologue(32);
            _buf.CallLabel("era_type_entry_at");
            _buf.B(0x8B, 0x40, 0x0C); // Flags
            _buf.B(0xC1, 0xE8, 0x01); // >> 1
            _buf.B(0x83, 0xE0, 0x01); // & 1
            EmitEpilogue();

            // obj* era_type_new_default(rcx = typeIdx)
            string ndNoCtor = _buf.NewLabel("nd_noctor");
            _buf.Mark("era_type_new_default");
            EmitPrologue(48);
            _buf.CallLabel("era_type_entry_at");
            _buf.B(0x48, 0x89, 0xC6); // rsi = TypeEntry*
            _buf.B(0x8B, 0x4E, 0x24); // ecx = ObjectByteSize ([rsi+36])
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0xC3); // rbx = obj
            _buf.B(0x8B, 0x0E);       // ecx = TypeId
            _buf.B(0x48, 0x89, 0x0B); // [rbx] = TypeId
            _buf.B(0x8B, 0x46, 0x10); // eax = DefaultCtorRva ([rsi+16])
            _buf.B(0x85, 0xC0); _buf.Jcc(0x84, ndNoCtor);
            _buf.MovRegMemData64(2, _layout.ImageBaseOffset); // rdx = ImageBase
            _buf.B(0x48, 0x01, 0xD0); // rax = ImageBase + ctorRva
            _buf.B(0x48, 0x89, 0xD9); // rcx = obj
            _buf.B(0xFF, 0xD0);       // call rax
            _buf.Mark(ndNoCtor);
            _buf.B(0x48, 0x89, 0xD8); // return obj
            EmitEpilogue();

            // Helper: MethodEntry* era_method_entry_at(rcx = typeIdx, rdx = methodIdx)
            _buf.Mark("era_method_entry_at");
            EmitPrologue(32);
            _buf.B(0x48, 0x89, 0xD6); // rsi = methodIdx
            _buf.CallLabel("era_type_entry_at");
            _buf.B(0x8B, 0x48, 0x20); // ecx = MethodsOffset ([rax+32])
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x48, 0x01, 0xC8); // rax = MethodsBase
            _buf.B(0x48, 0x6B, 0xF6, 28); // rsi = methodIdx * 28
            _buf.B(0x48, 0x01, 0xF0); // rax = MethodEntry*
            EmitEpilogue();

            // int64 era_type_method_count(rcx = typeIdx)
            _buf.Mark("era_type_method_count");
            EmitPrologue(32);
            _buf.CallLabel("era_type_entry_at");
            _buf.B(0x8B, 0x40, 0x1C); // [rax+28]
            EmitEpilogue();

            // String* era_type_method_name(rcx = typeIdx, rdx = methodIdx)
            _buf.Mark("era_type_method_name");
            EmitPrologue(32);
            _buf.CallLabel("era_method_entry_at");
            _buf.B(0x48, 0x63, 0x08);
            _buf.CallLabel("era_get_const_str");
            EmitEpilogue();

            // int64 era_type_method_param_count(rcx = typeIdx, rdx = methodIdx)
            _buf.Mark("era_type_method_param_count");
            EmitPrologue(32);
            _buf.CallLabel("era_method_entry_at");
            _buf.B(0x8B, 0x40, 0x10);
            EmitEpilogue();

            // int64 era_type_method_return_type(rcx = typeIdx, rdx = methodIdx)
            _buf.Mark("era_type_method_return_type");
            EmitPrologue(32);
            _buf.CallLabel("era_method_entry_at");
            _buf.B(0x8B, 0x40, 0x0C);
            EmitEpilogue();

            // String* era_type_method_param_name(rcx = typeIdx, rdx = methodIdx, r8 = pIdx)
            _buf.Mark("era_type_method_param_name");
            EmitPrologue(32);
            _buf.B(0x4C, 0x89, 0xC6); // rsi = pIdx
            _buf.CallLabel("era_method_entry_at");
            _buf.B(0x8B, 0x48, 0x14); // ecx = ParamsOffset ([rax+20])
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x48, 0x01, 0xC8);
            _buf.B(0x48, 0x8D, 0x04, 0xF0); // lea rax, [rax + rsi*8]
            _buf.B(0x48, 0x63, 0x08);
            _buf.CallLabel("era_get_const_str");
            EmitEpilogue();

            // int64 era_type_method_param_type(rcx = typeIdx, rdx = methodIdx, r8 = pIdx)
            _buf.Mark("era_type_method_param_type");
            EmitPrologue(32);
            _buf.B(0x4C, 0x89, 0xC6);
            _buf.CallLabel("era_method_entry_at");
            _buf.B(0x8B, 0x48, 0x14);
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x48, 0x01, 0xC8);
            _buf.B(0x48, 0x8D, 0x04, 0xF0);
            _buf.B(0x8B, 0x40, 0x04);
            EmitEpilogue();

            // int64 era_type_method_invoke(rcx = typeIdx, rdx = methodIdx, r8 = instance, r9 = argsList)
            string invStatic = _buf.NewLabel("inv_static");
            string invArgsDone = _buf.NewLabel("inv_adone");
            string invCall = _buf.NewLabel("inv_call");
            _buf.Mark("era_type_method_invoke");
            EmitPrologue(80);
            _buf.B(0x4C, 0x89, 0x45, 0xF8); // [rbp-8] = instance
            _buf.B(0x4C, 0x89, 0x4D, 0xF0); // [rbp-16] = argsList
            _buf.CallLabel("era_method_entry_at");
            _buf.B(0x48, 0x89, 0xC6); // rsi = MethodEntry*
            _buf.B(0x8B, 0x5E, 0x04); // ebx = FuncRva
            _buf.MovRegMemData64(0, _layout.ImageBaseOffset);
            _buf.B(0x48, 0x01, 0xC3); // rbx = fnPtr
            _buf.B(0x48, 0x89, 0x5D, 0xE8); // [rbp-24] = fnPtr
            _buf.B(0x44, 0x8B, 0x66, 0x10); // r12d = paramCount
            _buf.B(0x48, 0x8B, 0x7D, 0xF0); // rdi = argsList (list.itemsPtr at [rdi+8])
            _buf.B(0x48, 0x85, 0xFF);
            string hasItems = _buf.NewLabel("inv_items");
            _buf.Jcc(0x84, hasItems);
            _buf.B(0x48, 0x8B, 0x7F, 0x08); // rdi = itemsPtr
            _buf.Mark(hasItems);

            _buf.B(0x83, 0x7E, 0x08, 0x00); // IsStatic == 0?
            _buf.Jcc(0x85, invStatic);
            // Instance call: rcx = instance, rdx = args[0], r8 = args[1], r9 = args[2]
            _buf.B(0x48, 0x8B, 0x4D, 0xF8); // rcx = instance
            _buf.B(0x45, 0x85, 0xE4); _buf.Jcc(0x84, invCall);
            _buf.B(0x48, 0x8B, 0x17);       // rdx = items[0]
            _buf.B(0x41, 0x83, 0xFC, 0x02); _buf.Jcc(0x8C, invCall);
            _buf.B(0x4C, 0x8B, 0x47, 0x08); // r8 = items[1]
            _buf.B(0x41, 0x83, 0xFC, 0x03); _buf.Jcc(0x8C, invCall);
            _buf.B(0x4C, 0x8B, 0x4F, 0x10); // r9 = items[2]
            _buf.Jmp(invCall);

            _buf.Mark(invStatic);
            _buf.B(0x45, 0x85, 0xE4); _buf.Jcc(0x84, invCall);
            _buf.B(0x48, 0x8B, 0x0F);       // rcx = items[0]
            _buf.B(0x41, 0x83, 0xFC, 0x02); _buf.Jcc(0x8C, invCall);
            _buf.B(0x48, 0x8B, 0x57, 0x08); // rdx = items[1]
            _buf.B(0x41, 0x83, 0xFC, 0x03); _buf.Jcc(0x8C, invCall);
            _buf.B(0x4C, 0x8B, 0x47, 0x10); // r8 = items[2]
            _buf.B(0x41, 0x83, 0xFC, 0x04); _buf.Jcc(0x8C, invCall);
            _buf.B(0x4C, 0x8B, 0x4F, 0x18); // r9 = items[3]
            _buf.Mark(invArgsDone);
            _buf.Mark(invCall);
            _buf.B(0x48, 0x8B, 0x45, 0xE8); // rax = fnPtr
            _buf.B(0xFF, 0xD0);             // call rax
            EmitEpilogue();

            // int64 era_obj_type_id(rcx = obj)
            _buf.Mark("era_obj_type_id");
            string otNull = _buf.NewLabel("ot_null");
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, otNull);
            _buf.B(0x48, 0x8B, 0x01, 0xC3);
            _buf.Mark(otNull);
            _buf.B(0x31, 0xC0, 0xC3);

            // int64 era_type_field_count(rcx = typeId)
            string tfcZero = _buf.NewLabel("tfc_z");
            _buf.Mark("era_type_field_count");
            EmitPrologue(32);
            _buf.CallLabel("era_find_type_by_id");
            _buf.B(0x48, 0x85, 0xC0); _buf.Jcc(0x84, tfcZero);
            _buf.B(0x8B, 0x40, 0x14);
            EmitEpilogue();
            _buf.Mark(tfcZero);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();

            // String* era_type_field_name(rcx = typeId, rdx = fIdx)
            string tfnEmpty = _buf.NewLabel("tfn_e");
            _buf.Mark("era_type_field_name");
            EmitPrologue(32);
            _buf.B(0x48, 0x89, 0xD6); // rsi = fIdx
            _buf.CallLabel("era_find_type_by_id");
            _buf.B(0x48, 0x85, 0xC0); _buf.Jcc(0x84, tfnEmpty);
            _buf.B(0x8B, 0x48, 0x18); // FieldsOffset
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x48, 0x01, 0xC8);
            _buf.B(0x48, 0x6B, 0xF6, 12);
            _buf.B(0x48, 0x01, 0xF0);
            _buf.B(0x48, 0x63, 0x08);
            _buf.CallLabel("era_get_const_str");
            EmitEpilogue();
            _buf.Mark(tfnEmpty);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.EmptyStrDataOffset);
            EmitEpilogue();

            // int64 era_type_field_type(rcx = typeId, rdx = fIdx)
            string tftZero = _buf.NewLabel("tft_z");
            _buf.Mark("era_type_field_type");
            EmitPrologue(32);
            _buf.B(0x48, 0x89, 0xD6);
            _buf.CallLabel("era_find_type_by_id");
            _buf.B(0x48, 0x85, 0xC0); _buf.Jcc(0x84, tftZero);
            _buf.B(0x8B, 0x48, 0x18);
            _buf.MovRegMemData64(0, _layout.TypeTablePtrOffset);
            _buf.B(0x48, 0x01, 0xC8);
            _buf.B(0x48, 0x6B, 0xF6, 12);
            _buf.B(0x48, 0x01, 0xF0);
            _buf.B(0x8B, 0x40, 0x04);
            EmitEpilogue();
            _buf.Mark(tftZero);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();

            // int64 era_obj_read_field_by_index(rcx = obj, rdx = fIdx)
            _buf.Mark("era_obj_read_field_by_index");
            string orfNull = _buf.NewLabel("orf_n");
            _buf.B(0x48, 0x85, 0xC9); _buf.Jcc(0x84, orfNull);
            _buf.B(0x48, 0x8B, 0x44, 0xD1, 0x08); // mov rax, [rcx + rdx*8 + 8]
            _buf.B(0xC3);
            _buf.Mark(orfNull);
            _buf.B(0x31, 0xC0, 0xC3);
        }

        private void EmitWinsock()
        {
            // int64 era_net_listen(rcx = port)
            string wsaOk = _buf.NewLabel("wsa_ok");
            string sockFail = _buf.NewLabel("sock_fail");
            _buf.Mark("era_net_listen");
            EmitPrologue(64);
            _buf.B(0x48, 0x89, 0xCB); // rbx = port
            _buf.MovRegMemData64(0, _layout.WsaReadyOffset);
            _buf.B(0x48, 0x85, 0xC0); _buf.Jcc(0x85, wsaOk);
            _buf.MovRcxImm32(512);
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0xC2); // rdx = lpWSAData
            _buf.MovRcxImm32(0x0202);
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "WSAStartup"));
            _buf.MovRaxImm32(1);
            _buf.MovMemData64Reg(_layout.WsaReadyOffset, 0);

            _buf.Mark(wsaOk);
            _buf.MovRcxImm32(2); // AF_INET
            _buf.MovRdxImm32(1); // SOCK_STREAM
            _buf.MovR8Imm32(6);  // IPPROTO_TCP
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "socket"));
            _buf.B(0x48, 0x83, 0xF8, 0xFF); _buf.Jcc(0x84, sockFail);
            _buf.B(0x48, 0x89, 0xC6); // rsi = sock

            // sockaddr_in (16 bytes at [rbp-16])
            _buf.B(0x48, 0xC7, 0x45, 0xF0, 0, 0, 0, 0);
            _buf.B(0x48, 0xC7, 0x45, 0xF8, 0, 0, 0, 0);
            _buf.B(0x66, 0xC7, 0x45, 0xF0, 0x02, 0x00); // sin_family = AF_INET (2)
            _buf.B(0x86, 0xDF);                         // xchg bh, bl (htons(port) in bx!)
            _buf.B(0x66, 0x89, 0x5D, 0xF2);             // sin_port = bx

            _buf.B(0x48, 0x89, 0xF1);                   // rcx = sock
            _buf.B(0x48, 0x8D, 0x55, 0xF0);             // rdx = &sockaddr_in
            _buf.MovR8Imm32(16);
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "bind"));
            _buf.B(0x85, 0xC0); _buf.Jcc(0x85, sockFail);

            _buf.B(0x48, 0x89, 0xF1);
            _buf.MovRdxImm32(16);
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "listen"));
            _buf.B(0x85, 0xC0); _buf.Jcc(0x85, sockFail);
            _buf.B(0x48, 0x89, 0xF0); // return sock
            EmitEpilogue();
            _buf.Mark(sockFail);
            _buf.B(0x48, 0xC7, 0xC0, 0xFF, 0xFF, 0xFF, 0xFF);
            EmitEpilogue();

            // int64 era_net_accept(rcx = serverSock)
            _buf.Mark("era_net_accept");
            EmitPrologue(48);
            _buf.B(0x31, 0xD2); // rdx = 0
            _buf.B(0x45, 0x31, 0xC0); // r8 = 0
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "accept"));
            EmitEpilogue();

            // String* era_net_recv_str(rcx = clientSock)
            string nrEmpty = _buf.NewLabel("nr_empty");
            _buf.Mark("era_net_recv_str");
            EmitPrologue(48);
            _buf.B(0x48, 0x89, 0xCB); // rbx = clientSock
            _buf.MovRcxImm32(8192);
            _buf.CallLabel("era_alloc");
            _buf.B(0x48, 0x89, 0xC6); // rsi = buf
            _buf.B(0x48, 0x89, 0xD9); // rcx = clientSock
            _buf.B(0x48, 0x89, 0xF2); // rdx = buf
            _buf.MovR8Imm32(8191);
            _buf.B(0x45, 0x31, 0xC9); // r9 = 0
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "recv"));
            _buf.B(0x85, 0xC0); _buf.Jcc(0x8E, nrEmpty);
            _buf.B(0x89, 0xC2); // edx = bytes
            _buf.B(0x48, 0x89, 0xF1); // rcx = buf
            _buf.CallLabel("era_str_from_parts");
            EmitEpilogue();
            _buf.Mark(nrEmpty);
            _buf.LeaRegSection(0, FixupSection.Data, _layout.EmptyStrDataOffset);
            EmitEpilogue();

            // int64 era_net_send_str(rcx = clientSock, rdx = str)
            string nsZero = _buf.NewLabel("ns_zero");
            _buf.Mark("era_net_send_str");
            EmitPrologue(48);
            _buf.B(0x48, 0x85, 0xD2); _buf.Jcc(0x84, nsZero);
            _buf.B(0x44, 0x8B, 0x42, 0x10); // r8d = str.len
            _buf.B(0x48, 0x8B, 0x52, 0x08); // rdx = str.ptr
            _buf.B(0x45, 0x31, 0xC9);       // r9d = 0
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "send"));
            _buf.B(0x48, 0x63, 0xC0);       // movsxd rax, eax
            EmitEpilogue();
            _buf.Mark(nsZero);
            _buf.B(0x31, 0xC0);
            EmitEpilogue();

            // int64 era_net_close(rcx = sock)
            _buf.Mark("era_net_close");
            EmitPrologue(32);
            _buf.RipCallIat(_imports.IatOffsetOf("WS2_32.dll", "closesocket"));
            _buf.B(0x48, 0x63, 0xC0);
            EmitEpilogue();
        }
    }
}
