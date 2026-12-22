using Factory.Core;

namespace Factory.UnitTests;

public class PrototypeUploadTests
{
    private static string? Error(params (string Path, string Content)[] files) => PrototypeUpload.Error(files);

    [Fact]
    public void Self_contained_files_pass()
    {
        Assert.Null(Error(
            ("index.html", "<link rel=\"stylesheet\" href=\"app.css\"><script src=\"js/app.js\"></script><a href=\"#list\">List</a>"),
            ("app.css", "body { background: url(data:image/png;base64,AA==); }"),
            ("js/app.js", "import { rows } from './data.js'; fetch('data/rows.json');"),
            ("data/rows.json", "[]"),
            ("logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>")));
    }

    [Theory]
    [InlineData("/index.html")]
    [InlineData("C:/x/index.html")]
    [InlineData("../index.html")]
    [InlineData("js/../../index.html")]
    [InlineData(@"js\..\..\index.html")]
    [InlineData("app.ts")]
    [InlineData("index")]
    [InlineData("")]
    public void A_path_outside_the_prototype_or_of_another_kind_is_refused(string path)
    {
        Assert.Equal($"'{path}' must be a relative path inside the prototype ending in .html, .css, .js, .svg or .json", Error((path, "x")));
    }

    [Fact]
    public void None_or_more_than_twenty_files_are_refused()
    {
        Assert.Equal("write 1 to 20 files", Error());
        Assert.Equal("write 1 to 20 files", Error([.. Enumerable.Range(1, 21).Select(i => ($"p{i}.html", "x"))]));
    }

    [Fact]
    public void More_than_one_MiB_in_all_is_refused()
    {
        Assert.Null(Error(("a.html", new string('x', 512 * 1024)), ("b.css", new string('x', 512 * 1024))));
        Assert.Equal("the prototype is over 1 MiB: keep it to its screens and a little fake data",
            Error(("a.html", new string('x', 512 * 1024)), ("b.css", new string('x', 512 * 1024 + 1))));
    }

    [Theory]
    [InlineData("<script src=\"https://cdn.example.com/react.js\"></script>")]
    [InlineData("<link href='http://fonts.example.com/x.css'>")]
    [InlineData("<img src=//cdn.example.com/a.png>")]
    [InlineData("body { font: url( \"https://fonts.example.com/a.woff\" ); }")]
    [InlineData("@import 'https://fonts.example.com/x.css';")]
    [InlineData("import React from \"https://esm.sh/react\";")]
    [InlineData("const m = await import('//esm.sh/react');")]
    public void A_file_that_loads_over_the_network_is_refused(string content)
    {
        Assert.Equal("'index.html' loads something over the network: inline it or leave it out, the prototype is self-contained",
            Error(("index.html", content)));
    }
}
