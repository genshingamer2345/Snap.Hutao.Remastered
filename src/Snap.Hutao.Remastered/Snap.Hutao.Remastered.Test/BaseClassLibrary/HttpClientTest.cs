using System.Net.Http;

namespace Snap.Hutao.Remastered.Test.BaseClassLibrary;

[TestClass]
public sealed class HttpClientTest
{
    [TestMethod]
    [Ignore("Upstream api.snaphutaorp.org is offline/unreachable from CI.")]
    public void RedirectionHeaderTest()
    {
        HttpClientHandler handler = new()
        {
            UseCookies = false,
            AllowAutoRedirect = false,
        };

        using (handler)
        {
            using (HttpClient httpClient = new(handler))
            {
                using (HttpRequestMessage request = new(HttpMethod.Get, "https://api.snaphutaorp.org/patch/hutao/download"))
                {
                    using (HttpResponseMessage response = httpClient.Send(request))
                    {
                        _ = response;
                    }
                }
            }
        }
    }
}