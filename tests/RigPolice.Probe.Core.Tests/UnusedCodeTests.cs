using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using RigPolice.Probe.Cli;
using RigPolice.Probe.Core.Snapshots;

namespace RigPolice.Probe.Core.Tests;

public sealed class UnusedCodeTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> Instructions = typeof(OpCodes).GetFields()
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    [Fact]
    public void Product_uses_all_its_code() =>
        AssertAllUsed("src", typeof(Snapshot).Assembly, typeof(ProbeVersion).Assembly);

    [Fact]
    public void Tests_use_all_their_code() =>
        AssertAllUsed("tests", typeof(UnusedCodeTests).Assembly);

    private static void AssertAllUsed(string folder, params Assembly[] assemblies)
    {
        string[] unused = [.. FindUnused(folder, assemblies)];
        Assert.True(unused.Length == 0, $"Unused code:\n{string.Join('\n', unused)}");
    }

    private static IEnumerable<string> FindUnused(string folder, Assembly[] assemblies)
    {
        Type[] types = [.. assemblies.SelectMany(assembly => assembly.GetTypes())];
        MethodBase[] methods = [.. types.SelectMany(type => type.GetMembers(Declared)).OfType<MethodBase>()];
        MemberInfo[] references = [.. methods.Where(method => !IsGenerated(method))
            .SelectMany(method => ReadReferences(method).Where(member => GetKey(member) != GetKey(method)))];
        var used = references.Select(GetKey).ToHashSet();
        var readByName = FindTypesReadByName(types, methods, references);
        var source = ReadSource(folder);

        Type[] written = [.. types.Where(type =>
            !type.FullName!.Contains('<') && !IsGenerated(type) && type != type.Assembly.EntryPoint?.DeclaringType)];

        var unusedTypes = written
            .Where(type => !HasTests(type) && Regex.Count(source, $@"\b{type.Name.Split('`')[0]}\b") < 2)
            .Select(type => type.FullName!);
        var unusedParameters = methods
            .Where(method => method.Name.Contains(">b__") || (IsWrittenByHand(method) && !IsGenerated(method)))
            .Where(method => written.Contains(FindWrittenType(method)) && !method.IsVirtual)
            .SelectMany(method => FindUnusedParameters(method)
                .Select(parameter => $"{method.DeclaringType!.FullName}.{method.Name}({parameter.Name})"));
        var unusedMembers =
            from type in written
            from member in type.GetMembers(Declared)
            where member switch
            {
                FieldInfo { IsLiteral: true } when type.IsEnum =>
                    !readByName.Contains(type) && !type.IsDefined(typeof(FlagsAttribute)) &&
                    !Regex.IsMatch(source, $@"\b{type.Name}\.{member.Name}\b"),
                FieldInfo { IsLiteral: true } => Regex.Count(source, $@"\b{member.Name}\b") < 2,
                FieldInfo field => !field.Name.Contains('<') && !(type.IsValueType && !field.IsStatic) && !used.Contains(GetKey(field)),
                MethodBase method => IsWrittenByHand(method) && !IsCalledFromOutside(method) &&
                    !(readByName.Contains(type) && IsReadByName(method)) &&
                    !used.Contains(GetKey(method)),
                _ => false,
            }
            select $"{type.FullName}.{member.Name}";

        return unusedTypes.Concat(unusedParameters).Concat(unusedMembers);
    }

    private static Type FindWrittenType(MethodBase method)
    {
        var type = method.DeclaringType!;
        while (type.Name.Contains('<') && type.DeclaringType is { } outer)
            type = outer;
        return type;
    }

    private static IEnumerable<ParameterInfo> FindUnusedParameters(MethodBase method)
    {
        if (method.GetMethodBody() is null)
            return [];

        var read = ReadInstructions(method).Select(GetArgument).ToHashSet();
        return method.GetParameters().Where(parameter =>
            parameter.Name is { } name && !name.StartsWith('_') && !name.StartsWith('<') &&
            !read.Contains(parameter.Position + (method.IsStatic ? 0 : 1)));
    }

    private static int? GetArgument((OpCode Code, byte[] Operand) instruction) => instruction.Code.Name switch
    {
        "ldarg.0" => 0,
        "ldarg.1" => 1,
        "ldarg.2" => 2,
        "ldarg.3" => 3,
        "ldarg.s" or "ldarga.s" => instruction.Operand[0],
        "ldarg" or "ldarga" => BitConverter.ToUInt16(instruction.Operand),
        _ => null,
    };

    private static bool IsReadByName(MethodBase method) => method.IsConstructor
        ? method == method.DeclaringType!.GetConstructors().MaxBy(constructor => constructor.GetParameters().Length)
        : method is { IsPublic: true, IsStatic: false } && method.Name.StartsWith("get_", StringComparison.Ordinal);

    private static bool HasTests(Type type) => type.GetMethods().Any(method => method.IsDefined(typeof(FactAttribute)));

    private static HashSet<Type> FindTypesReadByName(Type[] types, MethodBase[] methods, MemberInfo[] references)
    {
        var serialized = references.OfType<MethodInfo>()
            .Where(method => method.DeclaringType == typeof(JsonSerializer))
            .SelectMany(method => method.GetGenericArguments());
        var answers = methods.OfType<MethodInfo>()
            .Where(method => method.IsDefined(typeof(McpServerToolAttribute)))
            .Select(method => method.ReturnType);
        var dictionaryKeys = types.SelectMany(type => type.GetFields(Declared))
            .Where(field => field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            .Select(field => field.FieldType.GetGenericArguments()[0]);

        var found = new HashSet<Type>();
        var queue = new Queue<Type>([.. serialized, .. answers, .. dictionaryKeys]);
        while (queue.TryDequeue(out var type))
        {
            foreach (var part in type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments())
                queue.Enqueue(part);
            if (types.Contains(type) && found.Add(type))
            {
                foreach (var property in type.GetProperties())
                    queue.Enqueue(property.PropertyType);
            }
        }

        return found;
    }

    private static bool IsGenerated(MemberInfo member) =>
        !member.Name.Contains('<') && member.IsDefined(typeof(CompilerGeneratedAttribute), false);

    private static bool IsWrittenByHand(MethodBase method) =>
        !method.Name.Contains('<') && method.Name != "get_EqualityContract" &&
        (!IsGenerated(method) || Regex.IsMatch(method.Name, "^[gs]et_"));

    private static bool IsCalledFromOutside(MethodBase method) =>
        method is ConstructorInfo { IsStatic: true } or { IsVirtual: true, IsAbstract: false } ||
        method.IsDefined(typeof(McpServerToolAttribute)) || method.IsDefined(typeof(FactAttribute)) ||
        (method.IsConstructor && HasTests(method.DeclaringType!)) ||
        (method is MethodInfo { ReturnParameter: var result } && result.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)));

    private static (Module Module, int Token) GetKey(MemberInfo member) => (member.Module, member.MetadataToken);

    private static IEnumerable<MemberInfo> ReadReferences(MethodBase method) => ReadInstructions(method)
        .Where(instruction =>
            instruction.Code.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineTok &&
            instruction.Code != OpCodes.Stfld && instruction.Code != OpCodes.Stsfld)
        .Select(instruction => method.Module.ResolveMember(
            BitConverter.ToInt32(instruction.Operand), method.DeclaringType!.GetGenericArguments(),
            method is MethodInfo ? method.GetGenericArguments() : [])!);

    private static IEnumerable<(OpCode Code, byte[] Operand)> ReadInstructions(MethodBase method)
    {
        var code = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (var i = 0; i < code.Length;)
        {
            var instruction = Instructions[code[i] == 0xFE ? (short)(0xFE00 | code[i + 1]) : code[i]];
            i += instruction.Size;
            var length = instruction.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, i)),
                _ => 4,
            };
            yield return (instruction, code[i..(i + length)]);
            i += length;
        }
    }

    private static string ReadSource(string folder) => string.Join('\n',
        Directory.EnumerateFiles(Path.Combine(Root(), folder), "*.cs", SearchOption.AllDirectories)
            .Where(file => !Regex.IsMatch(file, @"[\\/]obj[\\/]"))
            .Select(File.ReadAllText));

    private static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
}
