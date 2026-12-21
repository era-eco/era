using System;
using System.Collections.Generic;
using System.Text;
using Era.M1.Compiler.Lexer;

namespace Era.M1.Compiler.Sema
{
    public enum EraTypeKind
    {
        Byte,
        Short,
        Char,
        Int32,
        Int64,
        Float32,
        Double,
        Boolean,
        String,
        List,
        Object,
        Function,
        Void,
        Null
    }

    public sealed class EraType : IEquatable<EraType>
    {
        public static readonly EraType Byte = new EraType(EraTypeKind.Byte, null, -1, null, null, "byte");
        public static readonly EraType Short = new EraType(EraTypeKind.Short, null, -1, null, null, "short");
        public static readonly EraType Char = new EraType(EraTypeKind.Char, null, -1, null, null, "char");
        public static readonly EraType Int32 = new EraType(EraTypeKind.Int32, null, -1, null, null, "int");
        public static readonly EraType Int64 = new EraType(EraTypeKind.Int64, null, -1, null, null, "long");
        public static readonly EraType Float32 = new EraType(EraTypeKind.Float32, null, -1, null, null, "float");
        public static readonly EraType Double = new EraType(EraTypeKind.Double, null, -1, null, null, "double");
        public static readonly EraType Number = Double;
        public static readonly EraType Boolean = new EraType(EraTypeKind.Boolean, null, -1, null, null, "bool");
        public static readonly EraType String = new EraType(EraTypeKind.String, null, -1, null, null, "String");
        public static readonly EraType Void = new EraType(EraTypeKind.Void, null, -1, null, null, "void");
        public static readonly EraType Null = new EraType(EraTypeKind.Null, null, -1, null, null, "null");

        public EraTypeKind Kind { get; private set; }
        public EraType ElementType { get; private set; }
        public int ObjectTypeId { get; private set; }
        public List<EraType> ParamTypes { get; private set; }
        public EraType ReturnType { get; private set; }
        public string Name { get; private set; }

        private EraType(
            EraTypeKind kind,
            EraType elementType,
            int objectTypeId,
            List<EraType> paramTypes,
            EraType returnType,
            string name)
        {
            Kind = kind;
            ElementType = elementType;
            ObjectTypeId = objectTypeId;
            ParamTypes = paramTypes;
            ReturnType = returnType;
            Name = name;
        }

        public bool IsNumeric
        {
            get
            {
                return Kind == EraTypeKind.Byte
                    || Kind == EraTypeKind.Short
                    || Kind == EraTypeKind.Int32
                    || Kind == EraTypeKind.Int64
                    || Kind == EraTypeKind.Float32
                    || Kind == EraTypeKind.Double;
            }
        }

        public bool IsNumericOrChar
        {
            get
            {
                return IsNumeric || Kind == EraTypeKind.Char;
            }
        }

        public bool IsInt32Backed
        {
            get
            {
                return Kind == EraTypeKind.Byte
                    || Kind == EraTypeKind.Short
                    || Kind == EraTypeKind.Char
                    || Kind == EraTypeKind.Int32;
            }
        }

        public bool IsReferenceType
        {
            get
            {
                return Kind == EraTypeKind.String
                    || Kind == EraTypeKind.List
                    || Kind == EraTypeKind.Object
                    || Kind == EraTypeKind.Function;
            }
        }

        public static EraType ListOf(EraType elementType)
        {
            if (elementType == null)
            {
                throw new ArgumentNullException("elementType");
            }
            return new EraType(EraTypeKind.List, elementType, -1, null, null, "List<" + elementType.Name + ">");
        }

        public static EraType Object(int typeId, string typeName)
        {
            return new EraType(EraTypeKind.Object, null, typeId, null, null, typeName ?? string.Empty);
        }

        public static EraType Function(List<EraType> paramTypes, EraType returnType)
        {
            var copy = new List<EraType>(paramTypes != null ? paramTypes.Count : 0);
            var sb = new StringBuilder();
            sb.Append("(");
            if (paramTypes != null)
            {
                for (int i = 0; i < paramTypes.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    copy.Add(paramTypes[i]);
                    sb.Append(paramTypes[i].Name);
                }
            }
            EraType ret = returnType ?? Void;
            sb.Append(") -> ");
            sb.Append(ret.Name);
            return new EraType(EraTypeKind.Function, null, -1, copy, ret, sb.ToString());
        }

        public static bool CanImplicitlyWiden(EraType from, EraType to)
        {
            if (from == null || to == null) return false;
            if (from.Kind == EraTypeKind.Byte)
            {
                return to.Kind == EraTypeKind.Short
                    || to.Kind == EraTypeKind.Int32
                    || to.Kind == EraTypeKind.Int64
                    || to.Kind == EraTypeKind.Float32
                    || to.Kind == EraTypeKind.Double;
            }
            if (from.Kind == EraTypeKind.Short)
            {
                return to.Kind == EraTypeKind.Int32
                    || to.Kind == EraTypeKind.Int64
                    || to.Kind == EraTypeKind.Float32
                    || to.Kind == EraTypeKind.Double;
            }
            if (from.Kind == EraTypeKind.Char)
            {
                return to.Kind == EraTypeKind.Int32
                    || to.Kind == EraTypeKind.Int64
                    || to.Kind == EraTypeKind.Float32
                    || to.Kind == EraTypeKind.Double;
            }
            if (from.Kind == EraTypeKind.Int32)
            {
                return to.Kind == EraTypeKind.Int64
                    || to.Kind == EraTypeKind.Float32
                    || to.Kind == EraTypeKind.Double;
            }
            if (from.Kind == EraTypeKind.Int64)
            {
                return to.Kind == EraTypeKind.Double;
            }
            if (from.Kind == EraTypeKind.Float32)
            {
                return to.Kind == EraTypeKind.Double;
            }
            return false;
        }

        public static EraType PromoteNumeric(EraType left, EraType right)
        {
            if (left == null || right == null || !left.IsNumericOrChar || !right.IsNumericOrChar)
            {
                return null;
            }
            if (left.Kind == EraTypeKind.Double || right.Kind == EraTypeKind.Double)
            {
                return Double;
            }
            if ((left.Kind == EraTypeKind.Int64 && right.Kind == EraTypeKind.Float32) ||
                (left.Kind == EraTypeKind.Float32 && right.Kind == EraTypeKind.Int64))
            {
                return Double;
            }
            if (left.Kind == EraTypeKind.Float32 || right.Kind == EraTypeKind.Float32)
            {
                return Float32;
            }
            if (left.Kind == EraTypeKind.Int64 || right.Kind == EraTypeKind.Int64)
            {
                return Int64;
            }
            return Int32;
        }

        public static bool AreAssignable(EraType targetType, EraType valueType)
        {
            if (targetType == null || valueType == null)
            {
                return false;
            }
            if (targetType.Equals(valueType))
            {
                return true;
            }
            if (CanImplicitlyWiden(valueType, targetType))
            {
                return true;
            }
            return targetType.IsReferenceType && valueType.Kind == EraTypeKind.Null;
        }

        public static bool AreComparable(EraType left, EraType right)
        {
            if (left == null || right == null)
            {
                return false;
            }
            if (left.Kind == EraTypeKind.Void || right.Kind == EraTypeKind.Void)
            {
                return false;
            }
            if (left.Equals(right))
            {
                return true;
            }
            if (left.IsNumericOrChar && right.IsNumericOrChar)
            {
                return true;
            }
            return (left.IsReferenceType && right.Kind == EraTypeKind.Null)
                || (right.IsReferenceType && left.Kind == EraTypeKind.Null);
        }

        public bool Equals(EraType other)
        {
            if (ReferenceEquals(other, null))
            {
                return false;
            }
            if (ReferenceEquals(this, other))
            {
                return true;
            }
            if (Kind != other.Kind)
            {
                return false;
            }
            if (Kind == EraTypeKind.List)
            {
                return Equals(ElementType, other.ElementType);
            }
            if (Kind == EraTypeKind.Object)
            {
                return ObjectTypeId == other.ObjectTypeId
                    && string.Equals(Name, other.Name, StringComparison.Ordinal);
            }
            if (Kind == EraTypeKind.Function)
            {
                if (!Equals(ReturnType, other.ReturnType)) return false;
                if (ParamTypes.Count != other.ParamTypes.Count) return false;
                for (int i = 0; i < ParamTypes.Count; i++)
                {
                    if (!Equals(ParamTypes[i], other.ParamTypes[i])) return false;
                }
                return true;
            }
            return true;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as EraType);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind * 397;
                if (ElementType != null) hash = hash * 31 + ElementType.GetHashCode();
                if (Kind == EraTypeKind.Object)
                {
                    hash = hash * 31 + ObjectTypeId;
                    hash = hash * 31 + (Name != null ? Name.GetHashCode() : 0);
                }
                if (Kind == EraTypeKind.Function)
                {
                    hash = hash * 31 + (ReturnType != null ? ReturnType.GetHashCode() : 0);
                    for (int i = 0; i < ParamTypes.Count; i++)
                    {
                        hash = hash * 31 + ParamTypes[i].GetHashCode();
                    }
                }
                return hash;
            }
        }

        public static bool operator ==(EraType left, EraType right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (ReferenceEquals(left, null) || ReferenceEquals(right, null)) return false;
            return left.Equals(right);
        }

        public static bool operator !=(EraType left, EraType right)
        {
            return !(left == right);
        }

        public override string ToString()
        {
            return Name;
        }
    }

    public enum DiagnosticSeverity
    {
        Error,
        Warning
    }

    public sealed class Diagnostic
    {
        public string Phase { get; private set; }
        public DiagnosticSeverity Severity { get; private set; }
        public string Message { get; private set; }
        public string Hint { get; private set; }
        public string Code { get; private set; }
        public SourceSpan Span { get; private set; }

        public Diagnostic(string phase, string message, SourceSpan span)
            : this(phase, DiagnosticSeverity.Error, message, span, null, null)
        {
        }

        public Diagnostic(string phase, DiagnosticSeverity severity, string message, SourceSpan span)
            : this(phase, severity, message, span, null, null)
        {
        }

        public Diagnostic(string phase, DiagnosticSeverity severity, string message, SourceSpan span, string hint, string code)
        {
            Phase = phase ?? "semantic";
            Severity = severity;
            Message = message ?? string.Empty;
            Hint = hint;
            Code = code;
            Span = span;
        }

        public bool IsGuardian
        {
            get { return string.Equals(Phase, "guardian", StringComparison.Ordinal); }
        }

        public override string ToString()
        {
            if (IsGuardian || !string.IsNullOrEmpty(Hint))
            {
                return GuardianFormatter.Format(this, null, null, Severity);
            }

            string severityText = Severity == DiagnosticSeverity.Warning ? "warning" : "error";
            return string.Format("{0}:{1}:{2}: {3} {4}: {5}",
                Span.File,
                Span.Line,
                Span.Column,
                Phase,
                severityText,
                Message);
        }
    }

    public sealed class SemanticException : Exception
    {
        public SourceSpan Span { get; private set; }
        public Diagnostic Diagnostic { get; private set; }
        public List<Diagnostic> Diagnostics { get; private set; }

        public SemanticException(string message, SourceSpan span)
            : this(new Diagnostic("semantic", DiagnosticSeverity.Error, message, span, null, null), null)
        {
        }

        public SemanticException(Diagnostic diagnostic)
            : this(diagnostic, null)
        {
        }

        public SemanticException(Diagnostic diagnostic, List<Diagnostic> allDiagnostics)
            : base(diagnostic != null ? diagnostic.Message : string.Empty)
        {
            Diagnostic primary = diagnostic ?? new Diagnostic("semantic", DiagnosticSeverity.Error, string.Empty, default(SourceSpan), null, null);
            Span = primary.Span;
            Diagnostic = primary;
            if (allDiagnostics != null && allDiagnostics.Count > 0)
            {
                Diagnostics = new List<Diagnostic>(allDiagnostics);
            }
            else
            {
                Diagnostics = new List<Diagnostic>(1);
                Diagnostics.Add(primary);
            }
        }
    }
}
