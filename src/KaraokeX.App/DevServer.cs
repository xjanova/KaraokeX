using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace KaraokeX.App;

/// <summary>
/// For tests only (--dev PORT): serves the interface on this PC, so that it can be opened and checked in a
/// normal browser with the real engine behind it.
/// </summary>
internal static class DevServer
{
    private sealed class Socket : IClient
    {
        private readonly Channel<string> _out = Channel.CreateBounded<string>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
        public void Send(string json) => _out.Writer.TryWrite(json);

        public async Task Run(WebSocket ws, Show show, CancellationToken stop)
        {
            show.Connect(this);
            var pump = Task.Run(async () => { await foreach (var m in _out.Reader.ReadAllAsync(stop)) await ws.SendAsync(Encoding.UTF8.GetBytes(m), WebSocketMessageType.Text, true, stop); }, stop);
            var buf = new byte[1 << 16];
            var all = new MemoryStream();
            try
            {
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, stop);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    all.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    show.Receive(this, Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length));
                    all.SetLength(0);
                }
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
            finally { show.Disconnect(this); _out.Writer.TryComplete(); try { await pump; } catch (Exception) { } }
        }
    }

    public static WebApplication Start(Show show, int port)
    {
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
        var app = b.Build();
        app.UseWebSockets();
        app.Use(async (http, next) => { http.Response.Headers.CacheControl = "no-store"; await next(); });
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = new PhysicalFileProvider(show.Options.Web) });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(show.Options.Web), ServeUnknownFileTypes = true });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(show.UserFolder), RequestPath = "/user" });
        app.Map("/ws", async (HttpContext http) =>
        {
            // another web page in the same browser must not be able to steer the program
            var origin = http.Request.Headers.Origin.ToString();
            if (!http.WebSockets.IsWebSocketRequest || origin != $"http://localhost:{port}" && origin != $"http://127.0.0.1:{port}") { http.Response.StatusCode = 403; return; }
            using var ws = await http.WebSockets.AcceptWebSocketAsync();
            await new Socket().Run(ws, show, http.RequestAborted);
        });
        app.StartAsync().GetAwaiter().GetResult();
        return app;
    }
}
