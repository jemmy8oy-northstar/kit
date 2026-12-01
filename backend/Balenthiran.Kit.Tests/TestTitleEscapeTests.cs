using System.Text.Json.Nodes;
using Balenthiran.Kit.Services;

namespace Balenthiran.Kit.Tests;

/// <summary>
/// A JS/TS test title is matched by its string VALUE, not its source spelling: a test written
/// <c>it('Lovable\'s sync')</c> is titled <c>Lovable's sync</c>.
/// </summary>
public class TestTitleEscapeTests
{
    private static readonly TestTitleReader Reader = new();

    private static string Read(string literal, string file = "a.test.ts")
    {
        var src = "it(" + literal + ", () => {});\n";
        var titles = Reader.Titles(file, src);
        Assert.Single(titles);
        Assert.Equal(titles.Count, Reader.ExpectedCount(file, src));
        return titles[0].Raw;
    }

    [Theory]
    [InlineData(@"'it\'s'", "it's")]
    [InlineData("\"say \\\"hi\\\"\"", "say \"hi\"")]
    [InlineData(@"'a\\b'", @"a\b")]
    [InlineData(@"'a\`b'", "a`b")]
    [InlineData(@"'a\nb'", "a\nb")]
    [InlineData(@"'a\tb'", "a\tb")]
    [InlineData(@"'café'", "café")]
    [InlineData(@"'smile \u{1F600}'", "smile \U0001F600")]
    [InlineData(@"'caf\xe9'", "café")]
    [InlineData(@"`it\'s`", "it's")]
    [InlineData(@"'no escapes'", "no escapes")]
    public void A_js_title_is_read_as_its_string_value(string literal, string expected)
    {
        Assert.Equal(expected, Read(literal));
    }

    [Fact]
    public void A_template_with_interpolation_is_left_as_written()
    {
        Assert.Equal(@"row ${n} it\'s", Read(@"`row ${n} it\'s`"));
    }

    [Fact]
    public void A_csharp_display_name_is_unaffected()
    {
        var src = "[" + "Fact(DisplayName = \"it\\'s\")]\npublic void M() { }\n";
        var titles = Reader.Titles("ThingTests.cs", src);

        Assert.Equal(@"it\'s", Assert.Single(titles).Raw);
    }

    [Fact]
    public void A_mapping_linking_the_decoded_title_finds_the_test()
    {
        const string src = "it('BEH-X-1: Lovable\\'s GitHub sync must be on', () => {});\n";
        var counter = new CoverageCounter(Reader);
        var reading = counter.ReadTitles([("a.test.ts", src)]);
        var map = JsonNode.Parse("""{"BEH-X-1": [{"file": "a.test.ts", "title": "BEH-X-1: Lovable's GitHub sync must be on"}]}""")!.AsObject();
        var behaviours = new BehaviourResolver().Resolve(new CorpusParser().Parse("behaviour BEH-X-1 \"a\"\n  when opens page:Home\n", "app.beh")).Behaviours;

        var counted = counter.Count(behaviours, map, reading.Titles, "app.tests.json");

        Assert.Empty(counted.Errors);
        Assert.Equal(["BEH-X-1"], counted.Covered.Select(b => b.Id));
    }
}
