namespace Factory.Cli.Abstractions;

/// <summary>A password typed by the human at the console, not echoed.</summary>
public interface IPasswordPrompt
{
    string Read(string prompt);
}
