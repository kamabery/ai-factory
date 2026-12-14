using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Deploy step 6a's pure part (contract, "Deploy", spec 28): the flag store from the preview's tfvars, and the rows from flags.json.</summary>
public class FlagRegistrationTests
{
    private const string Id = "/subscriptions/s-1/resourceGroups/rg-flags/providers/Microsoft.Storage/storageAccounts/stflags01";

    [Fact]
    public void The_store_is_the_flags_table_object_in_the_tfvars()
    {
        var tfvars = $$"""
            project_name = "todo"
            location     = "westus2"

            flags_table = {
              storage_account_id = "{{Id}}"
              name               = "todo"
            }
            """;

        Assert.Equal(new FlagTable("stflags01", "todo"), FlagRegistration.Store(tfvars));
    }

    [Fact]
    public void A_one_line_flags_table_is_read_too()
    {
        Assert.Equal(new FlagTable("stflags01", "todo"),
            FlagRegistration.Store($$"""flags_table = { name = "todo", storage_account_id = "{{Id}}" }"""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("project_name = \"todo\"\n")]
    [InlineData("flags_table = null\n")]
    [InlineData("# flags_table = {\n#   storage_account_id = \"/subscriptions/s/resourceGroups/r/providers/Microsoft.Storage/storageAccounts/a\"\n#   name = \"t\"\n# }\n")]
    [InlineData("flags_table = {\n  name = \"todo\"\n}\n")]
    public void No_flags_table_or_an_incomplete_one_is_no_store(string? tfvars)
    {
        Assert.Null(FlagRegistration.Store(tfvars));
    }

    [Fact]
    public void Each_flag_gets_a_row_per_environment_on_in_preview_and_its_default_elsewhere()
    {
        var rows = FlagRegistration.Rows("""[{ "key": "tags-page", "default": false }, { "key": "dark-mode", "default": true }]""");

        Assert.Equal(
        [
            new FlagRow("preview", "tags-page", true), new FlagRow("dev", "tags-page", false),
            new FlagRow("staging", "tags-page", false), new FlagRow("prod", "tags-page", false),
            new FlagRow("preview", "dark-mode", true), new FlagRow("dev", "dark-mode", true),
            new FlagRow("staging", "dark-mode", true), new FlagRow("prod", "dark-mode", true),
        ], rows);
    }

    [Fact]
    public void A_flags_description_rides_on_each_of_its_rows_and_a_blank_one_is_none()
    {
        var rows = FlagRegistration.Rows("""
            [{ "key": "tags-page", "default": false, "description": "Tags page" },
             { "key": "dark-mode", "default": true, "description": " " }, { "key": "x", "default": true, "description": 3 }]
            """);

        Assert.All(rows.Where(r => r.Key == "tags-page"), r => Assert.Equal("Tags page", r.Description));
        Assert.All(rows.Where(r => r.Key != "tags-page"), r => Assert.Null(r.Description));
    }

    [Theory]
    [InlineData("not json", "flags.json is not valid JSON")]
    [InlineData("""{ "key": "a" }""", "flags.json is not an array of flags")]
    [InlineData("""[{ "default": true }]""", "flags.json flag 1 has no key")]
    [InlineData("""[{ "key": "a", "default": "yes" }]""", "flags.json flag 'a' has no boolean default")]
    public void A_manifest_that_does_not_parse_is_refused_with_why(string manifest, string why)
    {
        Assert.StartsWith(why, Assert.Throws<FormatException>(() => FlagRegistration.Rows(manifest)).Message);
    }
}
