using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

#if RARITIES
namespace RoadMovie.Rarities;
#else
namespace RoadMovie;
#endif

// Bind metadata once, without invoking native methods or reading DefOf fields.
// Runtime objects, prices, inventories and map state are never cached here.
internal sealed class NativeApiContract
{
    private readonly Func<string, Type> resolve;
    private readonly List<string> problems = new();
    internal NativeApiContract(Func<string, Type> resolve = null) => this.resolve = resolve ?? AccessTools.TypeByName;

    internal Type Type(string name, Type parent = null)
    {
        Type type = Lookup(() => resolve(name));
        if (type == null || type.ContainsGenericParameters || parent != null && !parent.IsAssignableFrom(type))
        { problems.Add(name + (parent == null ? " (type missing)" : " (requires " + parent.FullName + ")")); return null; }
        return type;
    }
    internal FieldInfo Field(Type type, string name, Type value, bool isStatic = false, bool writable = false)
    {
        FieldInfo field = type == null ? null : Lookup(() => AccessTools.Field(type, name));
        if (value == null || field?.FieldType != value || field.IsStatic != isStatic || writable && (field.IsInitOnly || field.IsLiteral))
        { Missing(type, name, "field " + Name(value) + (isStatic ? " static" : " instance") + (writable ? " writable" : "")); return null; }
        return field;
    }
    internal PropertyInfo Property(Type type, string name, Type value, bool writable = false)
    {
        PropertyInfo property = type == null ? null : Lookup(() => AccessTools.Property(type, name));
        if (value == null || property?.PropertyType != value || property.GetIndexParameters().Length != 0 ||
            property.GetGetMethod(true) is not MethodInfo getter || getter.IsStatic ||
            writable && (property.GetSetMethod(true) is not MethodInfo setter || setter.IsStatic))
        { Missing(type, name, "instance property " + Name(value) + (writable ? " get/set" : " get")); return null; }
        return property;
    }
    internal MethodInfo Method(Type type, string name, Type result, bool isStatic, params Type[] arguments)
    {
        MethodInfo method = type == null || arguments.Any(t => t == null) ? null : Lookup(() => AccessTools.Method(type, name, arguments));
        if (result == null || method?.ReturnType != result || method.IsStatic != isStatic || method.IsAbstract || method.ContainsGenericParameters ||
            !method.GetParameters().Select(p => p.ParameterType).SequenceEqual(arguments))
        { Missing(type, name, (isStatic ? "static " : "instance ") + Name(result) + " (" + string.Join(", ", arguments.Select(Name)) + ")"); return null; }
        return method;
    }
    internal bool Complete(string integration, out string problem, bool report = true)
    {
        problem = problems.Count == 0 ? null : "Unsupported " + integration + " API: " + string.Join("; ", problems) + ". Integration disabled.";
        if (problem != null && report) Log.Warning("[RM API] " + problem);
        return problem == null;
    }
    private void Missing(Type type, string name, string expected) => problems.Add((type?.FullName ?? "<missing type>") + "." + name + " (requires " + expected + ")");
    private static string Name(Type type) => type?.FullName ?? "<missing type>";
    private T Lookup<T>(Func<T> bind) where T : class
    {
        try { return bind(); }
        catch (Exception e) when (e is AmbiguousMatchException || e is TypeLoadException || e is ReflectionTypeLoadException)
        { problems.Add(e.GetType().Name + ": " + e.Message); return null; }
    }
}
