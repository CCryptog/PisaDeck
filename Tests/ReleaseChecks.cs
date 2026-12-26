using PisaDeck;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

static class ReleaseChecks
{
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now=new(2026,12,25,11,45,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()=>Now;
    }

    sealed class Server : HttpMessageHandler
    {
        public int Calls;
        public readonly Queue<HttpResponseMessage> Responses=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Calls++;
            await Task.Yield();
            return Responses.Dequeue();
        }
    }

    static async Task Failure(Task request,string message)
    {
        try { await request; }
        catch(HttpRequestException ex) when(ex.Message.Contains(message)) { return; }
        throw new Exception("Expected GitHub failure "+message);
    }

    public static async Task Run()
    {
        var temp=Directory.CreateTempSubdirectory("pisa-releases-");
        try
        {
            var clock=new Clock();
            var server=new Server();
            using var http=new HttpClient(server);
            var api=new ReleaseClient(http,temp.FullName,clock);
            var limited=new HttpResponseMessage(HttpStatusCode.Forbidden);
            limited.Headers.Add("X-RateLimit-Remaining","0");
            limited.Headers.Add("X-RateLimit-Reset",clock.Now.AddMinutes(10).ToUnixTimeSeconds().ToString());
            server.Responses.Enqueue(limited);
            await Failure(api.Catalog(),"限流");
            await Failure(api.Latest(),"限流");
            api=new ReleaseClient(http,temp.FullName,clock);
            clock.Now=clock.Now.AddMinutes(9);
            await Failure(api.Latest(),"限流");
            Checks.Expect(server.Calls==1,"shared rate limit survives restart");

            clock.Now=clock.Now.AddMinutes(2);
            server.Responses.Enqueue(new(HttpStatusCode.OK){Content=new StringContent("{\"tag_name\":\"v1.0.0\",\"assets\":[]}")});
            var results=await Task.WhenAll(api.Catalog(),api.Catalog());
            Checks.Expect(results.All(r=>r?.Tag=="v1.0.0") && server.Calls==2,"recover and coalesce");
            server.Responses.Enqueue(new(HttpStatusCode.Forbidden));
            await Failure(api.Latest(),"拒绝访问");
            var secondary=new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            secondary.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            server.Responses.Enqueue(secondary);
            await Failure(api.Latest(),"限流");
            clock.Now=clock.Now.AddSeconds(65);
            await Failure(api.Latest(),"限流");
            Checks.Expect(server.Calls==4 && (await api.Catalog())?.Tag=="v1.0.0","honor Retry-After with cached catalog");
            clock.Now=clock.Now.AddSeconds(30);
            server.Responses.Enqueue(new(HttpStatusCode.Forbidden){ReasonPhrase="rate limit exceeded"});
            await Failure(api.Latest(),"限流");
            clock.Now=clock.Now.AddSeconds(61);
            await Failure(api.Latest(),"限流");
            Checks.Expect(server.Calls==5,"secondary progressive backoff");
            clock.Now=clock.Now.AddMinutes(5);
            server.Responses.Enqueue(new(HttpStatusCode.NotFound));
            Checks.Expect(await api.Latest()==null,"missing release remains supported");
            Console.WriteLine("GitHub rate limit checks passed");
        }
        finally {temp.Delete(true);}
    }

    public static void LocalPackage(string path)
    {
        var temp=Directory.CreateTempSubdirectory("pisa-local-");
        AppContext.SetData("PisaDeck.TestRoot",temp.FullName);
        try
        {
            var ext=Extension.InstallLocal(path);
            Checks.Expect(Extension.Scan().Single().Fingerprint==ext.Fingerprint,"offline import");
            Checks.Expect(Settings.Load().Enabled?.Contains(ext.Fingerprint)!=true,"import without activation");
            try
            {
                Extension.Install(File.ReadAllBytes(path),"sha256:"+new string('0',64));
                throw new Exception("remote digest must be checked");
            }
            catch(InvalidDataException ex) when(ex.Message.Contains("校验失败")) { }
            Console.WriteLine("Local import passed: "+ext.Info.Name);
        }
        finally {AppContext.SetData("PisaDeck.TestRoot",null);temp.Delete(true);}
    }
}
