using System.Text;
using Factory.Store;

namespace Factory.IntegrationTests;

public class ProcessRunnerTests
{
    /// <summary>
    /// The factory CLI and git write UTF-8. Under the Windows service there is no UTF-8 console to inherit, and
    /// <c>product</c>'s "Adiós" came back as "AdiÃ³s" (spec 32's proof, I-046).
    /// </summary>
    [Fact]
    public void A_childs_output_is_read_as_UTF_8()
    {
        var file = Path.Combine(Path.GetTempPath(), $"utf8-{Guid.NewGuid():N}.config");
        File.WriteAllText(file, "[greet]\n\tbye = Adiós, mundo!\n", new UTF8Encoding(false));
        var was = Console.OutputEncoding;
        try
        {
            // The service's state: a console code page that is not UTF-8, which a child's output was decoded with.
            Console.OutputEncoding = Encoding.Latin1;
            var r = new ProcessRunner().Run("git", ["config", "--file", file, "--get", "greet.bye"], Path.GetTempPath());

            Assert.Equal((0, "Adiós, mundo!"), (r.ExitCode, r.StdOut.Trim()));
        }
        finally { Console.OutputEncoding = was; File.Delete(file); }
    }
}
