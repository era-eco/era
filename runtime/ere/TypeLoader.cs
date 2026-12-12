using System;
using System.Collections.Generic;
using Era.Stage0;

namespace Era.Runtime
{
    public sealed class LoadedType
    {
        public ErnTypeDesc Desc;
        public string Name;
        public string Package;
        public bool IsApplication { get { return (Desc.Flags & 1) != 0; } }
        public bool IsService { get { return (Desc.Flags & 2) != 0; } }
        public bool IsStdlib { get { return (Desc.Flags & 4) != 0; } }
        public int ObjectByteSize { get { return 8 + Desc.Fields.Count * 8; } }
    }

    public sealed class LoadedProgram
    {
        public ErnModule Module;
        public List<LoadedType> Types = new List<LoadedType>();
        public Dictionary<int, LoadedType> TypesById = new Dictionary<int, LoadedType>();
        public List<int> StringConstIndexes = new List<int>();
        public Dictionary<int, int> ConstPoolToStringTableIdx = new Dictionary<int, int>();
    }

    public static class TypeLoader
    {
        public static LoadedProgram Load(ErnModule module)
        {
            if (module == null) throw new Exception("Null .ern module");
            if (module.EntryFuncId < 0 || module.EntryFuncId >= module.Functions.Count)
            {
                throw new Exception("Invalid .ern entry function ID: " + module.EntryFuncId);
            }

            LoadedProgram prog = new LoadedProgram { Module = module };

            // Index all string constants so they map cleanly into the .data runtime string table.
            for (int i = 0; i < module.Constants.Count; i++)
            {
                if (module.Constants[i].Kind == ErnConstKind.Utf8String)
                {
                    prog.ConstPoolToStringTableIdx[i] = prog.StringConstIndexes.Count;
                    prog.StringConstIndexes.Add(i);
                }
            }

            // Load and validate every type descriptor at program load time.
            for (int i = 0; i < module.Types.Count; i++)
            {
                ErnTypeDesc td = module.Types[i];
                if (prog.TypesById.ContainsKey(td.TypeId))
                {
                    throw new Exception("Duplicate TypeId in .ern Type Metadata Table: " + td.TypeId);
                }

                for (int f = 0; f < td.Fields.Count; f++)
                {
                    if (td.Fields[f].ByteOffset < 8 || (td.Fields[f].ByteOffset % 8) != 0)
                    {
                        throw new Exception("Invalid field byte offset in type " + module.GetString(td.NameConstIdx));
                    }
                }

                for (int m = 0; m < td.Methods.Count; m++)
                {
                    int fnId = td.Methods[m].IrFuncId;
                    if (fnId < 0 || fnId >= module.Functions.Count)
                    {
                        throw new Exception("Invalid method IR function reference in type " + module.GetString(td.NameConstIdx));
                    }
                }

                LoadedType lt = new LoadedType
                {
                    Desc = td,
                    Name = module.GetString(td.NameConstIdx),
                    Package = module.GetString(td.PackageConstIdx)
                };
                prog.Types.Add(lt);
                prog.TypesById[td.TypeId] = lt;
            }

            return prog;
        }
    }
}
