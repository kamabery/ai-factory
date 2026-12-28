using Factory.Core;

namespace Factory.UnitTests;

/// <summary>screens.json (spec 38; contract, "The SRE stage"): what the UI reviewer asks to have pictures of.</summary>
public class ScreenListTests
{
    private static string One(string body) => $$"""[{"name":"list","preview":{"path":"/todos"},"prototype":{"path":"index.html"}{{body}}}]""";

    [Theory]
    [InlineData("")]
    [InlineData(""","theme":"dark","width":390""")]
    public void A_well_formed_list_has_no_error(string extra) => Assert.Null(ScreenList.Error(One(extra)));

    [Fact]
    public void A_job_with_no_prototype_lists_the_apps_side_only()
    {
        const string list = """[{"name":"a","preview":{"path":"/"}}]""";
        Assert.Null(ScreenList.Error(list, prototype: false));
        Assert.Equal("a: prototype.path must be a file in the prototype folder", ScreenList.Error(list));
    }

    [Fact]
    public void Steps_and_a_fragment_are_allowed() =>
        Assert.Null(ScreenList.Error("""[{"name":"dialog-2","preview":{"path":"/todos","do":[{"click":"Add todo"},{"fill":"Title","with":"a"},{"press":"Enter"}]},"prototype":{"path":"index.html#tags","do":[]}}]"""));

    [Theory]
    [InlineData(null, "not a JSON array of 1 to 12 screens")]
    [InlineData("{nope", "not a JSON array of 1 to 12 screens")]
    [InlineData("[]", "not a JSON array of 1 to 12 screens")]
    [InlineData("[1]", "screen 1 is not an object")]
    [InlineData("""[{"name":"../x"}]""", "screen 1's name must be lower-case letters, digits and hyphens, at most 40")]
    [InlineData("""[{"name":"a","prototype":{"path":"index.html"}}]""", "a: preview.path must start with /")]
    [InlineData("""[{"name":"a","preview":{"path":"//evil.test/x"},"prototype":{"path":"index.html"}}]""", "a: preview.path must start with /")]
    [InlineData("""[{"name":"a","preview":{"path":"/\\evil.test"},"prototype":{"path":"index.html"}}]""", "a: preview.path must start with /")]
    [InlineData("""[{"name":"a","preview":{"path":"/"},"prototype":{"path":"../spec.html"}}]""", "a: prototype.path must be a file in the prototype folder")]
    [InlineData("""[{"name":"a","preview":{"path":"/"},"prototype":{"path":"C:/x.html"}}]""", "a: prototype.path must be a file in the prototype folder")]
    [InlineData("""[{"name":"a","preview":{"path":"/","do":[{"hover":"x"}]},"prototype":{"path":"index.html"}}]""", "a: preview step 1 must be click, fill (with) or press")]
    [InlineData("""[{"name":"a","preview":{"path":"/"},"prototype":{"path":"index.html","do":[{"fill":"Title"}]}}]""", "a: prototype step 1 must be click, fill (with) or press")]
    public void Anything_else_is_named(string? json, string error) => Assert.Equal(error, ScreenList.Error(json));

    [Theory]
    [InlineData(""","theme":"blue" """, "list: theme must be light or dark")]
    [InlineData(""","width":100""", "list: width must be 320 to 2560")]
    [InlineData(""","width":"wide" """, "list: width must be 320 to 2560")]
    public void Theme_and_width_are_checked(string extra, string error) => Assert.Equal(error, ScreenList.Error(One(extra)));

    [Fact]
    public void Names_are_unique_and_there_are_at_most_12()
    {
        string List(IEnumerable<string> names) => "[" + string.Join(',', names.Select(n => One("")[1..^1].Replace("\"list\"", $"\"{n}\"", StringComparison.Ordinal))) + "]";

        Assert.Equal("a: two screens have this name", ScreenList.Error(List(["a", "a"])));
        Assert.Equal("not a JSON array of 1 to 12 screens", ScreenList.Error(List(Enumerable.Range(1, 13).Select(i => $"s{i}"))));
    }
}
