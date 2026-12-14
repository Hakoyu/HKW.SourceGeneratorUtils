#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;

namespace HKW.SourceGeneratorUtils;

/// <summary>
/// 单元测试助手
/// </summary>
internal static partial class TestHelper
{
    private const BindingFlags AllDeclaredMemberFlags =
        BindingFlags.Public
        | BindingFlags.NonPublic
        | BindingFlags.Static
        | BindingFlags.Instance
        | BindingFlags.DeclaredOnly;

    /// <summary>
    /// 获取类型
    /// </summary>
    /// <param name="typeName">类型名称</param>
    /// <returns>类型</returns>
    public static Type? GetType(string typeName)
    {
        return typeName switch
        {
            "void" => typeof(void),
            "bool" => typeof(bool),
            "byte" => typeof(byte),
            "sbyte" => typeof(sbyte),
            "short" => typeof(short),
            "ushort" => typeof(ushort),
            "int" => typeof(int),
            "uint" => typeof(uint),
            "long" => typeof(long),
            "ulong" => typeof(ulong),
            "nint" => typeof(nint),
            "nuint" => typeof(nuint),
            "float" => typeof(float),
            "double" => typeof(double),
            "decimal" => typeof(decimal),
            "char" => typeof(char),
            "string" => typeof(string),
            "object" => typeof(object),
            "dynamic" => typeof(object),
            _ => Type.GetType(typeName),
        };
    }

    /// <summary>
    /// 类型的别名
    /// </summary>
    public static ImmutableDictionary<Type, string> NameByType { get; } =
        ImmutableDictionary.CreateRange(
            new[]
            {
                new KeyValuePair<Type, string>(typeof(void), "void"),
                new KeyValuePair<Type, string>(typeof(bool), "bool"),
                new KeyValuePair<Type, string>(typeof(byte), "byte"),
                new KeyValuePair<Type, string>(typeof(sbyte), "sbyte"),
                new KeyValuePair<Type, string>(typeof(short), "short"),
                new KeyValuePair<Type, string>(typeof(ushort), "ushort"),
                new KeyValuePair<Type, string>(typeof(int), "int"),
                new KeyValuePair<Type, string>(typeof(uint), "uint"),
                new KeyValuePair<Type, string>(typeof(long), "long"),
                new KeyValuePair<Type, string>(typeof(ulong), "ulong"),
                new KeyValuePair<Type, string>(typeof(float), "float"),
                new KeyValuePair<Type, string>(typeof(double), "double"),
                new KeyValuePair<Type, string>(typeof(decimal), "decimal"),
                new KeyValuePair<Type, string>(typeof(char), "char"),
                new KeyValuePair<Type, string>(typeof(string), "string"),
                new KeyValuePair<Type, string>(typeof(object), "object"),
            }
        );

    private static string StripGenericArguments(string name)
    {
        var angleIndex = name.IndexOf('<');
        return angleIndex >= 0 ? name.Substring(0, angleIndex).Trim() : name;
    }
}
