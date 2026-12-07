using System.Net;
using Factory.Store;

namespace Factory.UnitTests;

/// <summary>The smoke's GET (deploy step 7): the front end is asked for as a browser navigation (spec 28, template B's F1 hosting).</summary>
public class HttpProbeTests
{
    private sealed class Capture : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") };
        }
    }

    [Fact]
    public void An_accept_is_sent_as_the_Accept_header()
    {
        var handler = new Capture();

        var r = new HttpProbe(new HttpClient(handler)).Get("https://web/", TimeSpan.FromSeconds(5), "text/html");

        Assert.Equal(200, r.Status);
        Assert.Equal("text/html", handler.Request!.Headers.Accept.ToString());
    }

    [Fact]
    public void No_accept_sends_no_Accept_header()
    {
        var handler = new Capture();

        new HttpProbe(new HttpClient(handler)).Get("https://web/api/health", TimeSpan.FromSeconds(5));

        Assert.Empty(handler.Request!.Headers.Accept);
    }
}
