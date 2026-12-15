using System.IO.Pipelines;
using System.Text;
using MyMouse.Plugins;

namespace MyMouse.Plugins.Tests;

public class ChannelTests
{
    private static PluginChannel Reading(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public async Task Reads_one_message_per_line_and_null_at_the_end()
    {
        await using var ch = Reading("{\"type\":\"hello\",\"api\":1}\r\n{\"type\":\"open\"}\n{\"type\":\"stop\"}");
        Assert.Equal(new HelloMessage(1), await ch.ReceiveAsync());
        Assert.IsType<OpenMessage>(await ch.ReceiveAsync());
        Assert.IsType<StopMessage>(await ch.ReceiveAsync()); // La última sin salto también vale.
        Assert.Null(await ch.ReceiveAsync());
    }

    [Fact]
    public async Task A_bad_line_throws_but_the_next_one_still_reads()
    {
        await using var ch = Reading("not json\n{\"type\":\"open\"}\n");
        var e = await Assert.ThrowsAsync<PluginProtocolException>(() => ch.ReceiveAsync());
        Assert.Equal(ErrorMessage.BadMessage, e.Code);
        Assert.IsType<OpenMessage>(await ch.ReceiveAsync());
    }

    [Fact]
    public async Task A_line_over_the_limit_is_skipped_with_too_long()
    {
        var huge = "{\"type\":\"log\",\"level\":\"info\",\"text\":\"" + new string('x', PluginApi.MaxLineBytes) + "\"}";
        await using var ch = Reading(huge + "\n{\"type\":\"open\"}\n");
        var e = await Assert.ThrowsAsync<PluginProtocolException>(() => ch.ReceiveAsync());
        Assert.Equal(ErrorMessage.TooLong, e.Code);
        Assert.IsType<OpenMessage>(await ch.ReceiveAsync());
    }

    [Fact]
    public async Task Sends_utf8_lines_without_bom()
    {
        var pipe = new Pipe();
        await using var writer = new PluginChannel(pipe.Writer.AsStream());
        await writer.SendAsync(new NotifyMessage("«api» te espera"));
        await writer.SendAsync(new StopMessage());
        await pipe.Writer.CompleteAsync();

        await using var reader = new PluginChannel(pipe.Reader.AsStream());
        Assert.Equal(new NotifyMessage("«api» te espera"), await reader.ReceiveAsync());
        Assert.IsType<StopMessage>(await reader.ReceiveAsync());
    }

    [Fact]
    public async Task Parallel_sends_do_not_mix_lines()
    {
        var buffer = new MemoryStream();
        var ch = new PluginChannel(buffer);
        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => ch.SendAsync(new LogMessage("info", new string((char)('a' + i % 26), 500))))));
        var lines = Encoding.UTF8.GetString(buffer.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(50, lines.Length);
        Assert.All(lines, l => Assert.IsType<LogMessage>(PluginCodec.Decode(l)));
    }
}
