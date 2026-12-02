using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Rustzor.Cli;

/// <summary>
/// Lines of source and IL offsets, both ways, from the portable PDBs the .NET
/// SDK writes beside an app's assemblies; and the names the runtime does not
/// keep: of locals, parameters, types and fields. Razor files work too: the
/// generated code carries <c>#line</c> directives back to the <c>.razor</c> file.
/// </summary>
public sealed class SourceMap : IDisposable
{
    private readonly List<Unit> _units = new();

    private sealed class Unit
    {
        public required string Name;
        public required PEReader Pe;
        public required MetadataReader Md;
        public required MetadataReaderProvider PdbProvider;
        public required MetadataReader Pdb;
    }

    public readonly record struct Location(string Assembly, int Token, int Offset, string Path, int Line, int Column);

    /// <summary>Reads every assembly in <paramref name="dir"/> that has a portable PDB beside it.</summary>
    public SourceMap(string dir)
    {
        foreach (var dll in Directory.GetFiles(dir, "*.dll"))
        {
            var pdb = Path.ChangeExtension(dll, ".pdb");
            if (!File.Exists(pdb)) continue;
            try
            {
                var pe = new PEReader(new MemoryStream(File.ReadAllBytes(dll)));
                var provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(File.ReadAllBytes(pdb)));
                var md = pe.GetMetadataReader();
                _units.Add(new Unit { Name = md.GetString(md.GetAssemblyDefinition().Name), Pe = pe, Md = md, PdbProvider = provider, Pdb = provider.GetMetadataReader() });
            }
            catch (BadImageFormatException)
            {
                // A Windows PDB or not .NET at all: no lines from it.
            }
        }
    }

    public IEnumerable<string> Assemblies => _units.Select(u => u.Name);

    private Unit? UnitOf(string assembly) => _units.FirstOrDefault(u => u.Name == assembly);

    private static string Norm(string path) => Path.GetFullPath(path).Replace('\\', '/').ToLowerInvariant();

    /// <summary>
    /// The first place at or after <paramref name="line"/> in a file where a
    /// program can stop, as the runtime names it; null if the file has none.
    /// </summary>
    public Location? Resolve(string path, int line)
    {
        var wanted = Norm(path);
        Location? best = null;
        foreach (var u in _units)
        {
            foreach (var mh in u.Pdb.MethodDebugInformation)
            {
                var info = u.Pdb.GetMethodDebugInformation(mh);
                if (info.SequencePointsBlob.IsNil) continue;
                foreach (var sp in info.GetSequencePoints())
                {
                    if (sp.IsHidden || sp.StartLine < line) continue;
                    if (Norm(u.Pdb.GetString(u.Pdb.GetDocument(sp.Document).Name)) != wanted) continue;
                    // The nearest line; on it, the leftmost statement, then the first offset.
                    if (best is { } b && (b.Line, b.Column, b.Offset).CompareTo((sp.StartLine, sp.StartColumn, sp.Offset)) <= 0) continue;
                    best = new Location(u.Name, Token(mh), sp.Offset, path, sp.StartLine, sp.StartColumn);
                }
            }
        }
        return best;
    }

    private static int Token(MethodDebugInformationHandle h) => MetadataTokens.GetToken(h.ToDefinitionHandle());

    /// <summary>The source line of an instruction: the last sequence point at or before it.</summary>
    public Location? Locate(string assembly, int token, int offset)
    {
        var u = UnitOf(assembly);
        if (u is null) return null;
        var handle = MetadataTokens.MethodDefinitionHandle(token & 0x00FF_FFFF);
        var info = u.Pdb.GetMethodDebugInformation(handle);
        if (info.SequencePointsBlob.IsNil) return null;
        SequencePoint? found = null;
        foreach (var sp in info.GetSequencePoints())
        {
            if (sp.IsHidden) continue;
            if (sp.Offset <= offset) found = sp;
            else break;
        }
        if (found is not { } f) return null;
        return new Location(assembly, token, offset, u.Pdb.GetString(u.Pdb.GetDocument(f.Document).Name), f.StartLine, f.StartColumn);
    }

    /// <summary>Local slot → name, for the scopes an offset is in.</summary>
    public Dictionary<int, string> Locals(string assembly, int token, int offset)
    {
        var names = new Dictionary<int, string>();
        var u = UnitOf(assembly);
        if (u is null) return names;
        var handle = MetadataTokens.MethodDefinitionHandle(token & 0x00FF_FFFF);
        foreach (var sh in u.Pdb.GetLocalScopes(handle))
        {
            var scope = u.Pdb.GetLocalScope(sh);
            if (offset < scope.StartOffset || offset >= scope.EndOffset) continue;
            foreach (var vh in scope.GetLocalVariables())
            {
                var v = u.Pdb.GetLocalVariable(vh);
                // Compiler temporaries are hidden, as in Visual Studio.
                if ((v.Attributes & LocalVariableAttributes.DebuggerHidden) != 0) continue;
                names[v.Index] = u.Pdb.GetString(v.Name);
            }
        }
        return names;
    }

    /// <summary>The method's name, its parameters' names and types (with <c>this</c> first for an instance method), and its locals' types.</summary>
    public (string Name, List<(string Name, string Type)> Params, List<string> LocalTypes) Method(string assembly, int token)
    {
        var u = UnitOf(assembly);
        if (u is null) return ("?", new(), new());
        var def = u.Md.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(token & 0x00FF_FFFF));
        var provider = new TypeNames(u.Md);
        var sig = def.DecodeSignature(provider, null);
        var parms = new List<(string, string)>();
        if (sig.Header.IsInstance) parms.Add(("this", TypeName(u.Md, def.GetDeclaringType())));
        var names = def.GetParameters().Select(h => u.Md.GetParameter(h)).Where(p => p.SequenceNumber > 0).ToDictionary(p => p.SequenceNumber, p => u.Md.GetString(p.Name));
        for (var i = 0; i < sig.ParameterTypes.Length; i++) parms.Add((names.GetValueOrDefault(i + 1, "arg" + i), sig.ParameterTypes[i]));
        var locals = new List<string>();
        if (def.RelativeVirtualAddress != 0)
        {
            var body = u.Pe.GetMethodBody(def.RelativeVirtualAddress);
            if (!body.LocalSignature.IsNil)
                locals.AddRange(u.Md.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(provider, null));
        }
        return (TypeName(u.Md, def.GetDeclaringType()) + "." + u.Md.GetString(def.Name), parms, locals);
    }

    private static string TypeName(MetadataReader md, TypeDefinitionHandle h)
    {
        var t = md.GetTypeDefinition(h);
        var name = md.GetString(t.Name);
        var outer = t.GetDeclaringType();
        return outer.IsNil ? name : TypeName(md, outer) + "." + name;
    }

    /// <summary>The name of one of the app's types, and its instance fields in the order the runtime keeps them.</summary>
    public (string Name, List<(string Name, string Type)> Fields)? Type(int assemblyIndexInPage, string[] pageAssemblies, int token)
    {
        if (assemblyIndexInPage < 0 || assemblyIndexInPage >= pageAssemblies.Length) return null;
        var u = UnitOf(pageAssemblies[assemblyIndexInPage]);
        if (u is null) return null;
        var handle = MetadataTokens.TypeDefinitionHandle(token & 0x00FF_FFFF);
        var fields = new List<(string, string)>();
        Collect(u, handle, fields);
        return (TypeName(u.Md, handle), fields);
    }

    /// <summary>Base class first, as the runtime lays fields out, when the base is in the same assembly.</summary>
    private static void Collect(Unit u, TypeDefinitionHandle h, List<(string, string)> fields)
    {
        var t = u.Md.GetTypeDefinition(h);
        if (t.BaseType.Kind == HandleKind.TypeDefinition) Collect(u, (TypeDefinitionHandle)t.BaseType, fields);
        else if (t.BaseType.Kind is HandleKind.TypeReference or HandleKind.TypeSpecification)
        {
            var baseName = t.BaseType.Kind == HandleKind.TypeReference ? u.Md.GetString(u.Md.GetTypeReference((TypeReferenceHandle)t.BaseType).Name) : "";
            // A base from elsewhere has fields this does not know: names would be off by them.
            if (baseName is not ("Object" or "ValueType")) fields.Add(("(base " + baseName + ")", ""));
        }
        var provider = new TypeNames(u.Md);
        foreach (var fh in t.GetFields())
        {
            var f = u.Md.GetFieldDefinition(fh);
            if ((f.Attributes & (FieldAttributes.Static | FieldAttributes.Literal)) != 0) continue;
            fields.Add((Pretty(u.Md.GetString(f.Name)), f.DecodeSignature(provider, null)));
        }
    }

    /// <summary><c>&lt;Name&gt;k__BackingField</c> reads as <c>Name</c>.</summary>
    public static string Pretty(string name)
    {
        if (name.StartsWith('<'))
        {
            var end = name.IndexOf('>');
            if (end > 1) return name[1..end];
        }
        return name;
    }

    public void Dispose()
    {
        foreach (var u in _units)
        {
            u.Pe.Dispose();
            u.PdbProvider.Dispose();
        }
    }

    /// <summary>C#-style type names from signatures.</summary>
    private sealed class TypeNames : ISignatureTypeProvider<string, object?>
    {
        private readonly MetadataReader _md;

        public TypeNames(MetadataReader md) => _md = md;

        public string GetPrimitiveType(PrimitiveTypeCode code) => code switch
        {
            PrimitiveTypeCode.Boolean => "bool",
            PrimitiveTypeCode.Char => "char",
            PrimitiveTypeCode.SByte => "sbyte",
            PrimitiveTypeCode.Byte => "byte",
            PrimitiveTypeCode.Int16 => "short",
            PrimitiveTypeCode.UInt16 => "ushort",
            PrimitiveTypeCode.Int32 => "int",
            PrimitiveTypeCode.UInt32 => "uint",
            PrimitiveTypeCode.Int64 => "long",
            PrimitiveTypeCode.UInt64 => "ulong",
            PrimitiveTypeCode.Single => "float",
            PrimitiveTypeCode.Double => "double",
            PrimitiveTypeCode.String => "string",
            PrimitiveTypeCode.Object => "object",
            PrimitiveTypeCode.Void => "void",
            PrimitiveTypeCode.IntPtr => "nint",
            PrimitiveTypeCode.UIntPtr => "nuint",
            _ => code.ToString(),
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => TypeName(reader, handle);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var name = reader.GetString(reader.GetTypeReference(handle).Name);
            var tick = name.IndexOf('`');
            return tick > 0 ? name[..tick] : name;
        }

        public string GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, context);

        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
        public string GetByReferenceType(string elementType) => "ref " + elementType;
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPinnedType(string elementType) => elementType;
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
            genericType == "Nullable" && typeArguments.Length == 1 ? typeArguments[0] + "?" : genericType + "<" + string.Join(", ", typeArguments) + ">";
        public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
        public string GetGenericTypeParameter(object? context, int index) => "!" + index;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetFunctionPointerType(MethodSignature<string> signature) => "delegate*";
    }
}
