namespace Factory.Store.Abstractions;

/// <summary>Waiting between polls (a GitHub run, a smoke url, a sign-in retry); tests pass time instead.</summary>
public interface IPause
{
    void Sleep(TimeSpan time);
}
