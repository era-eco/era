using System;
using System.Collections.Generic;
using System.Text;

namespace Era.Runtime
{
    public enum FixupSection
    {
        Text,
        Rdata,
        Idata,
        Data
    }

    public sealed class LabelFixup
    {
        public int CodePos;
        public string Label;
    }

    public sealed class SectionFixup
    {
        public int CodePos;
        public FixupSection TargetSection;
        public int TargetOffset;
        public bool IsRelativeRip; // true = patch (targetRva - instrEndRva), false = patch raw RVA uint32
    }

    public sealed class RdataFixup
    {
        public int RdataPos;
        public FixupSection TargetSection;
        public int TargetOffset;
    }

    public sealed class DataFixup
    {
        public int DataPos;
        public FixupSection TargetSection;
        public int TargetOffset;
    }

    public sealed class X64Buffer
    {
        public readonly List<byte> Code = new List<byte>();
        public readonly List<byte> Rdata = new List<byte>(new byte[] { 0 });
        public readonly List<byte> Data = new List<byte>();
        public readonly Dictionary<string, int> Labels = new Dictionary<string, int>(StringComparer.Ordinal);

        private readonly List<LabelFixup> _labelFixups = new List<LabelFixup>();
        private readonly List<SectionFixup> _sectionFixups = new List<SectionFixup>();
        private readonly List<RdataFixup> _rdataFixups = new List<RdataFixup>();
        private readonly List<DataFixup> _dataFixups = new List<DataFixup>();
        private readonly Dictionary<string, int> _rawStrings = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _nextLabelId;

        public uint TextRva { get; private set; }
        public uint RdataRva { get; private set; }
        public uint IdataRva { get; private set; }
        public uint DataRva { get; private set; }
        public uint ImageSize { get; private set; }

        public string NewLabel(string prefix)
        {
            return prefix + "_" + (_nextLabelId++);
        }

        public void Mark(string label)
        {
            if (Labels.ContainsKey(label)) throw new Exception("Duplicate x64 label: " + label);
            Labels[label] = Code.Count;
        }

        public void B(params byte[] bytes) { Code.AddRange(bytes); }
        public void I32(int v) { Code.AddRange(BitConverter.GetBytes(v)); }
        public void U32(uint v) { Code.AddRange(BitConverter.GetBytes(v)); }
        public void I64(long v) { Code.AddRange(BitConverter.GetBytes(v)); }
        public void U64(ulong v) { Code.AddRange(BitConverter.GetBytes(v)); }

        public int AddRdataBytes(byte[] bytes)
        {
            while ((Rdata.Count % 8) != 0) Rdata.Add(0);
            int off = Rdata.Count;
            Rdata.AddRange(bytes);
            return off;
        }

        public int AddRdataUtf8Z(string text)
        {
            int off;
            if (_rawStrings.TryGetValue(text, out off)) return off;
            byte[] utf8 = Encoding.UTF8.GetBytes(text ?? "");
            off = Rdata.Count;
            Rdata.AddRange(utf8);
            Rdata.Add(0);
            _rawStrings[text] = off;
            return off;
        }

        public int AllocData(int byteCount)
        {
            while ((Data.Count % 8) != 0) Data.Add(0);
            int off = Data.Count;
            for (int i = 0; i < byteCount; i++) Data.Add(0);
            return off;
        }

        public void PatchDataI32(int offset, int val)
        {
            byte[] b = BitConverter.GetBytes(val);
            for (int i = 0; i < 4; i++) Data[offset + i] = b[i];
        }

        public void PatchDataI64(int offset, long val)
        {
            byte[] b = BitConverter.GetBytes(val);
            for (int i = 0; i < 8; i++) Data[offset + i] = b[i];
        }

        public void PatchRdataI32(int offset, int val)
        {
            byte[] b = BitConverter.GetBytes(val);
            for (int i = 0; i < 4; i++) Rdata[offset + i] = b[i];
        }

        public void AddDataRvaRef(int dataPos, FixupSection target, int targetOffset)
        {
            _dataFixups.Add(new DataFixup { DataPos = dataPos, TargetSection = target, TargetOffset = targetOffset });
        }

        public void AddRdataTextRvaRef(int rdataPos, string label)
        {
            // Deferred via label lookup during ResolveAndPatch
            _rdataTextLabels.Add(new KeyValuePair<int, string>(rdataPos, label));
        }

        private readonly List<KeyValuePair<int, string>> _rdataTextLabels = new List<KeyValuePair<int, string>>();

        // Jumps and calls to labels
        public void Jmp(string label)
        {
            B(0xE9);
            int pos = Code.Count;
            I32(0);
            _labelFixups.Add(new LabelFixup { CodePos = pos, Label = label });
        }

        public void Jcc(byte cc2, string label)
        {
            B(0x0F, cc2);
            int pos = Code.Count;
            I32(0);
            _labelFixups.Add(new LabelFixup { CodePos = pos, Label = label });
        }

        public void CallLabel(string label)
        {
            B(0xE8);
            int pos = Code.Count;
            I32(0);
            _labelFixups.Add(new LabelFixup { CodePos = pos, Label = label });
        }

        // RIP-relative accesses to sections
        public void RipCallIat(int iatOffset)
        {
            B(0xFF, 0x15);
            int pos = Code.Count;
            I32(0);
            _sectionFixups.Add(new SectionFixup { CodePos = pos, TargetSection = FixupSection.Idata, TargetOffset = iatOffset, IsRelativeRip = true });
        }

        public void LeaRegSection(int reg, FixupSection sec, int offset)
        {
            // reg: 0=RAX, 1=RCX, 2=RDX, 3=RBX, 8=R8, 9=R9, 10=R10, 11=R11
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            byte modrm = (byte)(0x05 | ((reg & 7) << 3));
            B(rex, 0x8D, modrm);
            int pos = Code.Count;
            I32(0);
            _sectionFixups.Add(new SectionFixup { CodePos = pos, TargetSection = sec, TargetOffset = offset, IsRelativeRip = true });
        }

        public void MovRegMemData64(int reg, int dataOffset)
        {
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            byte modrm = (byte)(0x05 | ((reg & 7) << 3));
            B(rex, 0x8B, modrm);
            int pos = Code.Count;
            I32(0);
            _sectionFixups.Add(new SectionFixup { CodePos = pos, TargetSection = FixupSection.Data, TargetOffset = dataOffset, IsRelativeRip = true });
        }

        public void MovMemData64Reg(int dataOffset, int reg)
        {
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            byte modrm = (byte)(0x05 | ((reg & 7) << 3));
            B(rex, 0x89, modrm);
            int pos = Code.Count;
            I32(0);
            _sectionFixups.Add(new SectionFixup { CodePos = pos, TargetSection = FixupSection.Data, TargetOffset = dataOffset, IsRelativeRip = true });
        }

        public void MovRaxImm32(int val) { B(0x48, 0xC7, 0xC0); I32(val); }
        public void MovRcxImm32(int val) { B(0x48, 0xC7, 0xC1); I32(val); }
        public void MovRdxImm32(int val) { B(0x48, 0xC7, 0xC2); I32(val); }
        public void MovR8Imm32(int val) { B(0x49, 0xC7, 0xC0); I32(val); }
        public void MovR9Imm32(int val) { B(0x49, 0xC7, 0xC1); I32(val); }
        public void MovRaxImm64(long val) { B(0x48, 0xB8); I64(val); }

        public void LoadSlot(int reg, int slot)
        {
            int disp = -(slot + 1) * 8;
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            if (disp >= -128 && disp <= 127)
            {
                B(rex, 0x8B, (byte)(0x45 | ((reg & 7) << 3)), unchecked((byte)disp));
            }
            else
            {
                B(rex, 0x8B, (byte)(0x85 | ((reg & 7) << 3)));
                I32(disp);
            }
        }

        public void StoreSlot(int slot, int reg)
        {
            int disp = -(slot + 1) * 8;
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            if (disp >= -128 && disp <= 127)
            {
                B(rex, 0x89, (byte)(0x45 | ((reg & 7) << 3)), unchecked((byte)disp));
            }
            else
            {
                B(rex, 0x89, (byte)(0x85 | ((reg & 7) << 3)));
                I32(disp);
            }
        }

        public void StoreOutArgRsp(int outIdx, int reg)
        {
            int disp = 32 + outIdx * 8;
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            if (disp <= 127)
            {
                B(rex, 0x89, (byte)(0x44 | ((reg & 7) << 3)), 0x24, (byte)disp);
            }
            else
            {
                B(rex, 0x89, (byte)(0x84 | ((reg & 7) << 3)), 0x24);
                I32(disp);
            }
        }

        public void LoadInArgRbp(int reg, int inIdx)
        {
            int disp = 16 + inIdx * 8;
            byte rex = (byte)(0x48 | (reg >= 8 ? 0x04 : 0));
            if (disp <= 127)
            {
                B(rex, 0x8B, (byte)(0x45 | ((reg & 7) << 3)), (byte)disp);
            }
            else
            {
                B(rex, 0x8B, (byte)(0x85 | ((reg & 7) << 3)));
                I32(disp);
            }
        }

        public static uint Align(uint n, uint a) { return (n + a - 1) & ~(a - 1); }

        public void ResolveAndPatch(int idataSize)
        {
            if (Data.Count == 0) AllocData(8);
            if (Rdata.Count == 0) Rdata.Add(0);

            TextRva = 0x1000;
            RdataRva = Align(TextRva + (uint)Code.Count, 0x1000);
            IdataRva = Align(RdataRva + (uint)Rdata.Count, 0x1000);
            DataRva = Align(IdataRva + (uint)idataSize, 0x1000);
            ImageSize = Align(DataRva + (uint)Data.Count, 0x1000);

            for (int i = 0; i < _labelFixups.Count; i++)
            {
                LabelFixup lf = _labelFixups[i];
                int target;
                if (!Labels.TryGetValue(lf.Label, out target))
                {
                    throw new Exception("Unknown x64 label: " + lf.Label);
                }
                int rel = target - (lf.CodePos + 4);
                byte[] b = BitConverter.GetBytes(rel);
                for (int k = 0; k < 4; k++) Code[lf.CodePos + k] = b[k];
            }

            for (int i = 0; i < _sectionFixups.Count; i++)
            {
                SectionFixup sf = _sectionFixups[i];
                uint secRva = GetSectionRva(sf.TargetSection);
                uint targetRva = secRva + (uint)sf.TargetOffset;
                uint instrEndRva = TextRva + (uint)sf.CodePos + 4;
                int val = sf.IsRelativeRip ? unchecked((int)(targetRva - instrEndRva)) : unchecked((int)targetRva);
                byte[] b = BitConverter.GetBytes(val);
                for (int k = 0; k < 4; k++) Code[sf.CodePos + k] = b[k];
            }

            for (int i = 0; i < _rdataFixups.Count; i++)
            {
                RdataFixup rf = _rdataFixups[i];
                uint targetRva = GetSectionRva(rf.TargetSection) + (uint)rf.TargetOffset;
                byte[] b = BitConverter.GetBytes(targetRva);
                for (int k = 0; k < 4; k++) Rdata[rf.RdataPos + k] = b[k];
            }

            for (int i = 0; i < _dataFixups.Count; i++)
            {
                DataFixup df = _dataFixups[i];
                uint targetRva = GetSectionRva(df.TargetSection) + (uint)df.TargetOffset;
                byte[] b = BitConverter.GetBytes(targetRva);
                for (int k = 0; k < 4; k++) Data[df.DataPos + k] = b[k];
            }

            for (int i = 0; i < _rdataTextLabels.Count; i++)
            {
                int rdataPos = _rdataTextLabels[i].Key;
                string label = _rdataTextLabels[i].Value;
                int codeOff;
                if (!Labels.TryGetValue(label, out codeOff)) throw new Exception("Unknown rdata code label: " + label);
                uint rva = TextRva + (uint)codeOff;
                PatchRdataI32(rdataPos, unchecked((int)rva));
            }
        }

        private uint GetSectionRva(FixupSection s)
        {
            if (s == FixupSection.Text) return TextRva;
            if (s == FixupSection.Rdata) return RdataRva;
            if (s == FixupSection.Idata) return IdataRva;
            return DataRva;
        }
    }
}
