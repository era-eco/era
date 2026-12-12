using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Era.Runtime
{
    public sealed class PeImportDll
    {
        public string Name;
        public string[] Functions;
        public PeImportDll(string name, params string[] funcs) { Name = name; Functions = funcs; }
    }

    public sealed class PeImportTable
    {
        public readonly List<PeImportDll> Dlls = new List<PeImportDll>();
        public byte[] Data;
        public uint DirectorySize;
        public uint IatOffset;
        public uint IatSize;

        private readonly Dictionary<string, int> _iatOffsets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IatPatchEntry> _patches = new List<IatPatchEntry>();

        private sealed class IatPatchEntry
        {
            public int DllIndex;
            public int FuncIndex;
            public int IltPos;
            public int IatPos;
            public int NameHintPos;
            public int DllNamePos;
            public int DescPos;
        }

        public PeImportTable(bool includeWinsock)
        {
            Dlls.Add(new PeImportDll(
                "KERNEL32.dll",
                "ExitProcess",
                "GetStdHandle",
                "ReadFile",
                "WriteFile",
                "GetProcessHeap",
                "HeapAlloc",
                "HeapReAlloc",
                "QueryPerformanceCounter",
                "QueryPerformanceFrequency",
                "CreateFileA",
                "GetFileSizeEx",
                "CloseHandle",
                "GetFileAttributesA",
                "GetCommandLineA",
                "GetEnvironmentVariableA"
            ));
            if (includeWinsock)
            {
                Dlls.Add(new PeImportDll(
                    "WS2_32.dll",
                    "WSAStartup",
                    "socket",
                    "bind",
                    "listen",
                    "accept",
                    "recv",
                    "send",
                    "closesocket",
                    "WSACleanup"
                ));
            }
            ReserveLayout();
        }

        private static int Align(int n, int a) { return (n + a - 1) & ~(a - 1); }

        private void ReserveLayout()
        {
            int cursor = (Dlls.Count + 1) * 20;
            int[] ilt = new int[Dlls.Count];
            int[] iat = new int[Dlls.Count];
            int[] dllName = new int[Dlls.Count];
            int[][] names = new int[Dlls.Count][];

            for (int d = 0; d < Dlls.Count; d++)
            {
                cursor = Align(cursor, 8);
                ilt[d] = cursor;
                cursor += (Dlls[d].Functions.Length + 1) * 8;
            }
            for (int d = 0; d < Dlls.Count; d++)
            {
                cursor = Align(cursor, 8);
                iat[d] = cursor;
                cursor += (Dlls[d].Functions.Length + 1) * 8;
            }
            for (int d = 0; d < Dlls.Count; d++)
            {
                names[d] = new int[Dlls[d].Functions.Length];
                for (int j = 0; j < names[d].Length; j++)
                {
                    cursor = Align(cursor, 2);
                    names[d][j] = cursor;
                    cursor += 2 + Encoding.ASCII.GetByteCount(Dlls[d].Functions[j]) + 1;
                }
            }
            for (int d = 0; d < Dlls.Count; d++)
            {
                dllName[d] = cursor;
                cursor += Encoding.ASCII.GetByteCount(Dlls[d].Name) + 1;
            }

            Data = new byte[Align(cursor, 16)];
            DirectorySize = (uint)((Dlls.Count + 1) * 20);
            IatOffset = (uint)iat[0];
            IatSize = (uint)(Dlls.Sum(x => x.Functions.Length + 1) * 8);

            for (int d = 0; d < Dlls.Count; d++)
            {
                for (int j = 0; j < Dlls[d].Functions.Length; j++)
                {
                    int iatSlotOffset = iat[d] + j * 8;
                    _iatOffsets[Dlls[d].Name + "!" + Dlls[d].Functions[j]] = iatSlotOffset;
                    _patches.Add(new IatPatchEntry
                    {
                        DllIndex = d,
                        FuncIndex = j,
                        IltPos = ilt[d] + j * 8,
                        IatPos = iatSlotOffset,
                        NameHintPos = names[d][j],
                        DllNamePos = dllName[d],
                        DescPos = d * 20
                    });
                }
            }
        }

        public int IatOffsetOf(string dll, string func)
        {
            int off;
            if (!_iatOffsets.TryGetValue(dll + "!" + func, out off))
            {
                throw new Exception("Missing import: " + dll + "!" + func);
            }
            return off;
        }

        public byte[] BuildForRva(uint idataRva)
        {
            byte[] buf = new byte[Data.Length];
            bool[] dllWritten = new bool[Dlls.Count];
            for (int i = 0; i < _patches.Count; i++)
            {
                IatPatchEntry p = _patches[i];
                if (!dllWritten[p.DllIndex])
                {
                    dllWritten[p.DllIndex] = true;
                    P32(buf, p.DescPos, idataRva + (uint)p.IltPos); // note first entry IltPos matches ilt[d]
                    P32(buf, p.DescPos + 12, idataRva + (uint)p.DllNamePos);
                    P32(buf, p.DescPos + 16, idataRva + (uint)p.IatPos);
                    byte[] dn = Encoding.ASCII.GetBytes(Dlls[p.DllIndex].Name);
                    Buffer.BlockCopy(dn, 0, buf, p.DllNamePos, dn.Length);
                }
                uint hn = idataRva + (uint)p.NameHintPos;
                P64(buf, p.IltPos, hn);
                P64(buf, p.IatPos, hn);
                P16(buf, p.NameHintPos, 0);
                byte[] fn = Encoding.ASCII.GetBytes(Dlls[p.DllIndex].Functions[p.FuncIndex]);
                Buffer.BlockCopy(fn, 0, buf, p.NameHintPos + 2, fn.Length);
            }
            return buf;
        }

        private static void P16(byte[] b, int p, ushort v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, p, 2); }
        private static void P32(byte[] b, int p, uint v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, p, 4); }
        private static void P64(byte[] b, int p, ulong v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, p, 8); }
    }

    public static class PeEmitter
    {
        private const int FileAlign = 0x200;
        private const int SectionAlign = 0x1000;
        private const int HeadersSize = 0x400;

        private static int Align(int n, int a) { return (n + a - 1) & ~(a - 1); }
        private static void P16(byte[] b, int p, ushort v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, p, 2); }
        private static void P32(byte[] b, int p, uint v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, p, 4); }
        private static void P64(byte[] b, int p, ulong v) { Buffer.BlockCopy(BitConverter.GetBytes(v), 0, b, p, 8); }

        private static void WriteSectionHeader(byte[] b, int p, string name, uint vs, uint va, uint raw, uint rawPtr, uint flags)
        {
            byte[] x = Encoding.ASCII.GetBytes(name);
            Buffer.BlockCopy(x, 0, b, p, Math.Min(8, x.Length));
            P32(b, p + 8, vs);
            P32(b, p + 12, va);
            P32(b, p + 16, raw);
            P32(b, p + 20, rawPtr);
            P32(b, p + 36, flags);
        }

        public static byte[] BuildPe32Plus(X64Buffer buf, PeImportTable imports)
        {
            byte[] text = buf.Code.ToArray();
            byte[] rdata = buf.Rdata.ToArray();
            byte[] idata = imports.BuildForRva(buf.IdataRva);
            byte[] data = buf.Data.ToArray();

            int tr = Math.Max(FileAlign, Align(text.Length, FileAlign));
            int rr = Math.Max(FileAlign, Align(rdata.Length, FileAlign));
            int ir = Math.Max(FileAlign, Align(idata.Length, FileAlign));
            int dr = Math.Max(FileAlign, Align(data.Length, FileAlign));

            int rpText = HeadersSize;
            int rpRdata = rpText + tr;
            int rpIdata = rpRdata + rr;
            int rpData = rpIdata + ir;

            byte[] file = new byte[rpData + dr];
            P16(file, 0, 0x5A4D); // MZ
            P32(file, 0x3C, 0x80);
            int pe = 0x80;
            P32(file, pe, 0x00004550); // PE\0\0
            int coff = pe + 4;
            P16(file, coff, 0x8664); // AMD64
            P16(file, coff + 2, 4);  // 4 sections: .text, .rdata, .idata, .data
            P16(file, coff + 16, 240); // OptionalHeader size
            P16(file, coff + 18, 0x0022); // EXECUTABLE_IMAGE | LARGE_ADDRESS_AWARE

            int opt = coff + 20;
            P16(file, opt, 0x20B); // PE32+
            file[opt + 2] = 8;
            P32(file, opt + 4, (uint)tr);
            P32(file, opt + 8, (uint)(rr + ir + dr));
            P32(file, opt + 16, buf.TextRva); // AddressOfEntryPoint
            P32(file, opt + 20, buf.TextRva); // BaseOfCode
            P64(file, opt + 24, 0x140000000); // ImageBase
            P32(file, opt + 32, SectionAlign);
            P32(file, opt + 36, FileAlign);
            P16(file, opt + 40, 6);
            P16(file, opt + 48, 6);
            P32(file, opt + 56, buf.ImageSize); // SizeOfImage (dynamic!)
            P32(file, opt + 60, HeadersSize);
            P16(file, opt + 68, 3); // Windows CUI (Console)
            P16(file, opt + 70, 0x0100); // NX_COMPAT
            P64(file, opt + 72, 0x100000);
            P64(file, opt + 80, 0x1000);
            P64(file, opt + 88, 0x100000);
            P64(file, opt + 96, 0x1000);
            P32(file, opt + 108, 16);
            P32(file, opt + 120, buf.IdataRva);
            P32(file, opt + 124, imports.DirectorySize);
            P32(file, opt + 208, buf.IdataRva + imports.IatOffset);
            P32(file, opt + 212, imports.IatSize);

            int sh = opt + 240;
            WriteSectionHeader(file, sh, ".text", (uint)text.Length, buf.TextRva, (uint)tr, (uint)rpText, 0x60000020);
            WriteSectionHeader(file, sh + 40, ".rdata", (uint)rdata.Length, buf.RdataRva, (uint)rr, (uint)rpRdata, 0x40000040);
            WriteSectionHeader(file, sh + 80, ".idata", (uint)idata.Length, buf.IdataRva, (uint)ir, (uint)rpIdata, 0xC0000040);
            WriteSectionHeader(file, sh + 120, ".data", (uint)data.Length, buf.DataRva, (uint)dr, (uint)rpData, 0xC0000040);

            Buffer.BlockCopy(text, 0, file, rpText, text.Length);
            Buffer.BlockCopy(rdata, 0, file, rpRdata, rdata.Length);
            Buffer.BlockCopy(idata, 0, file, rpIdata, idata.Length);
            Buffer.BlockCopy(data, 0, file, rpData, data.Length);
            return file;
        }
    }
}
