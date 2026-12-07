namespace Factory.Store.Abstractions;

/// <summary>The smoke check's GET (deploy step 7): never throws; a request that fails is status 0 with its error as the body.</summary>
public interface IHttpProbe
{
    /// <summary>GETs <paramref name="url"/>; <paramref name="accept"/>, when given, is its Accept header (a browser navigation sends text/html).</summary>
    ProbeResult Get(string url, TimeSpan timeout, string? accept = null);
}
