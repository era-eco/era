using System;
using System.IO;
using System.Runtime.InteropServices;
using Era.Stage0;

namespace Era.Runtime
{
    public static class EreHost
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr lpAddress, UIntPtr dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFree(IntPtr lpAddress, UIntPtr dwSize, uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr LoadLibraryA(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int EraEntryDelegate();

        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RESERVE = 0x2000;
        private const uint MEM_RELEASE = 0x8000;
        private const uint PAGE_READWRITE = 0x04;
        private const uint PAGE_EXECUTE_READ = 0x20;

        public static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                PrintUsage();
                return 2;
            }

            string cmd = args[0].ToLowerInvariant();
            string ernPath = args[1];
            string outExe = null;

            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "-o" && i + 1 < args.Length) outExe = args[++i];
                else
                {
                    Console.Error.WriteLine("Unexpected argument: " + args[i]);
                    return 2;
                }
            }

            if (!File.Exists(ernPath))
            {
                Console.Error.WriteLine("ERA Native Code file not found: " + ernPath);
                return 2;
            }

            try
            {
                ErnModule mod = ErnModule.ReadFromFile(ernPath);
                LoadedProgram prog = TypeLoader.Load(mod);

                if (cmd == "inspect")
                {
                    Console.Write(mod.DumpSummary());
                    Console.WriteLine("--- Runtime TypeLoader Check ---");
                    for (int i = 0; i < prog.Types.Count; i++)
                    {
                        LoadedType t = prog.Types[i];
                        Console.WriteLine("  Loaded type '" + t.Name + "' (pkg='" + t.Package + "', App=" + t.IsApplication + ", Service=" + t.IsService + ", size=" + t.ObjectByteSize + "B)");
                    }
                    return 0;
                }

                if (cmd == "build")
                {
                    if (string.IsNullOrEmpty(outExe))
                    {
                        outExe = Path.Combine(
                            Path.GetDirectoryName(Path.GetFullPath(ernPath)),
                            Path.GetFileNameWithoutExtension(ernPath) + ".exe");
                    }
                    X64ConversionResult res = X64NativeConverter.Convert(prog, false);
                    byte[] pe = PeEmitter.BuildPe32Plus(res.Buffer, res.Imports);
                    string dir = Path.GetDirectoryName(Path.GetFullPath(outExe));
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(outExe, pe);
                    return 0;
                }

                if (cmd == "run")
                {
                    X64ConversionResult res = X64NativeConverter.Convert(prog, true);
                    return ExecuteInMemory(res);
                }

                PrintUsage();
                return 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERA Runtime Environment error: " + ex.Message);
                return 1;
            }
        }

        private static int ExecuteInMemory(X64ConversionResult res)
        {
            X64Buffer buf = res.Buffer;
            IntPtr mem = VirtualAlloc(IntPtr.Zero, new UIntPtr(buf.ImageSize), MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (mem == IntPtr.Zero) throw new Exception("VirtualAlloc failed");

            try
            {
                byte[] text = buf.Code.ToArray();
                byte[] rdata = buf.Rdata.ToArray();
                byte[] data = buf.Data.ToArray();

                Marshal.Copy(text, 0, IntPtr.Add(mem, (int)buf.TextRva), text.Length);
                Marshal.Copy(rdata, 0, IntPtr.Add(mem, (int)buf.RdataRva), rdata.Length);
                Marshal.Copy(data, 0, IntPtr.Add(mem, (int)buf.DataRva), data.Length);

                // Resolve native OS imports directly into the in-memory IAT table.
                for (int d = 0; d < res.Imports.Dlls.Count; d++)
                {
                    PeImportDll dll = res.Imports.Dlls[d];
                    IntPtr hMod = LoadLibraryA(dll.Name);
                    if (hMod == IntPtr.Zero) throw new Exception("Failed to load " + dll.Name);
                    for (int f = 0; f < dll.Functions.Length; f++)
                    {
                        IntPtr fnPtr = GetProcAddress(hMod, dll.Functions[f]);
                        if (fnPtr == IntPtr.Zero) throw new Exception("Missing proc " + dll.Name + "!" + dll.Functions[f]);
                        int iatSlot = res.Imports.IatOffsetOf(dll.Name, dll.Functions[f]);
                        Marshal.WriteInt64(IntPtr.Add(mem, (int)buf.IdataRva + iatSlot), fnPtr.ToInt64());
                    }
                }

                uint oldProt;
                VirtualProtect(IntPtr.Add(mem, (int)buf.TextRva), new UIntPtr((uint)text.Length), PAGE_EXECUTE_READ, out oldProt);

                IntPtr entryPtr = IntPtr.Add(mem, (int)buf.TextRva);
                EraEntryDelegate entry = (EraEntryDelegate)Marshal.GetDelegateForFunctionPointer(entryPtr, typeof(EraEntryDelegate));
                return entry();
            }
            finally
            {
                VirtualFree(mem, UIntPtr.Zero, MEM_RELEASE);
            }
        }

        private static void PrintUsage()
        {
            Console.Error.WriteLine("ERA Runtime Environment (ERE)");
            Console.Error.WriteLine("Usage:");
            Console.Error.WriteLine("  era run <program.ern>");
            Console.Error.WriteLine("  era build <program.ern> [-o <output.exe>]");
            Console.Error.WriteLine("  era inspect <program.ern>");
        }
    }
}
