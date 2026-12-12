// ERA Windows x64 object allocation primitive.
internal sealed class ObjectsRuntimeEmitter
{
    private readonly CodeBuf code;
    private readonly ImportTable imports;
    public ObjectsRuntimeEmitter(CodeBuf c,ImportTable i){code=c;imports=i;}
    internal void EmitObjectAllocRuntime()
    {
        string failed=code.NewLabel(),ready=code.NewLabel();
        code.Mark("era_object_alloc");
        code.B(0x48,0x83,0xEC,0x28,0x89,0x4C,0x24,0x20);
        code.RipCall(imports.Iat("KERNEL32.dll","GetProcessHeap"));
        code.B(0x48,0x89,0xC1,0x31,0xD2,0x44,0x8B,0x44,0x24,0x20);
        code.RipCall(imports.Iat("KERNEL32.dll","HeapAlloc"));
        code.B(0x48,0x85,0xC0);code.Jcc(0x85,ready);
        code.Mark(failed);code.B(0xB9,0x05,0,0,0);code.RipCall(imports.Iat("KERNEL32.dll","ExitProcess"));code.B(0x0F,0x0B);
        code.Mark(ready);code.B(0x48,0x83,0xC4,0x28,0xC3);
    }
}
