using System.Text;
using Factory.Cli.Abstractions;

namespace Factory.Cli;

/// <summary>Reads a password from the console without echoing it; Enter ends it, Backspace takes a character back.</summary>
public sealed class ConsolePasswordPrompt : IPasswordPrompt
{
    public string Read(string prompt)
    {
        Console.Error.Write(prompt);
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; continue; }
            if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
        Console.Error.WriteLine();
        return text.ToString();
    }
}
