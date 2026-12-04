using System.Text.Json;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Reports;
using Xunit;

namespace ArgoBooks.Tests.Models;

/// <summary>
/// Duplicating an element, and undoing its delete, both work from its Clone, so a setting Clone
/// leaves out comes back at its default.
/// </summary>
public class ReportElementCloneTests
{
    public static TheoryData<Type> ElementTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var type in typeof(ReportElementBase).Assembly.GetTypes()
                     .Where(t => t.IsSubclassOf(typeof(ReportElementBase)) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null))
            data.Add(type);
        return data;
    }

    [Theory]
    [MemberData(nameof(ElementTypes))]
    public void Clone_KeepsEverySetting(Type type)
    {
        var element = (ReportElementBase)Activator.CreateInstance(type)!;
        foreach (var property in type.GetProperties().Where(p => p.CanWrite && p.SetMethod!.IsPublic && p.Name != nameof(ReportElementBase.Id)))
        {
            if (Changed(property.PropertyType, property.GetValue(element)) is { } value)
                property.SetValue(element, value);
        }

        Assert.Equal(Saved(element), Saved(element.Clone()));
    }

    private static object? Changed(Type type, object? value) => value switch
    {
        bool b => !b,
        int i => i + 1,
        double d => d + 1.5,
        float f => f + 1.5f,
        decimal m => m + 1.5m,
        string s => s + "x",
        Enum e when Enum.GetValues(type).Length > 1 =>
            Enum.GetValues(type).Cast<object>().First(v => !v.Equals(e)),
        _ => null
    };

    private static string Saved(ReportElementBase element)
    {
        var json = JsonNode.Parse(JsonSerializer.Serialize(element, element.GetType()))!.AsObject();
        json.Remove("id");
        return json.ToJsonString();
    }
}
