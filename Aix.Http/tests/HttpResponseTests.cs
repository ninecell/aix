using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Aix.Http.Tests;

// 验证响应的正文、内容类型和自定义头能一起正确更新。
public class HttpResponseTests
{
    // 客户端应能按原字段名读出数字和中文字符串，无需再次解析正文。
    [Fact]
    public void Json_保留状态码和对象结构()
    {
        var response = HttpResponse.Json(new { Id = 7, Name = "示例" }, HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Created, response.Status);
        Assert.Equal("application/json; charset=utf-8", response.ContentType);
        using var json = JsonDocument.Parse(response.Body);
        Assert.Equal(7, json.RootElement.GetProperty("Id").GetInt32());
        Assert.Equal("示例", json.RootElement.GetProperty("Name").GetString());
    }

    // 错误正文应是只含 Error 字段的对象，便于客户端统一读取。
    [Fact]
    public void Error_使用指定状态码和错误消息()
    {
        var response = HttpResponse.Error(HttpStatusCode.NotFound, "Not found.");

        Assert.Equal(HttpStatusCode.NotFound, response.Status);
        Assert.Equal("{\"Error\":\"Not found.\"}", Encoding.UTF8.GetString(response.Body));
    }

    // 连续从文本换成对象再换成字节数组，最终应按二进制发送，长度留给服务器计算。
    [Fact]
    public void WithBody_替换内容时不会保留上次的类型或长度()
    {
        var response = new HttpResponse().WithBody("hello").WithBody(new { Ok = true });
        Assert.Equal("application/json; charset=utf-8", response.ContentType);
        Assert.Equal("{\"Ok\":true}", Encoding.UTF8.GetString(response.Body));

        response.WithBody(new byte[] { 0, 255 });
        Assert.Equal("application/octet-stream", response.ContentType);
        Assert.Equal(new byte[] { 0, 255 }, response.Body);
        Assert.DoesNotContain("Content-Length", response.Headers.Keys);
    }

    // 同名头只保留最后一个值，Content-Type 不应再出现在额外响应头中。
    [Fact]
    public void 响应头_忽略大小写_内容类型只有一处()
    {
        var response = HttpResponse.Text("OK").WithHeader("X-Result", "old")
            .WithHeader("x-result", "new").WithHeader("Content-Type", "text/html");
        Assert.Equal("text/html", response.ContentType);
        Assert.Equal("new", response.Headers["X-RESULT"]);
        Assert.Single(response.Headers);
    }

    // 即使用混合大小写设置保留字段，也应抛出参数异常。
    [Theory]
    [InlineData("content-LENGTH")]
    [InlineData("Transfer-Encoding")]
    [InlineData("Connection")]
    public void 响应头_拒绝覆盖服务器管理的字段(string name)
    {
        Assert.Throws<ArgumentException>(() => HttpResponse.Text("OK").WithHeader(name, "1"));
    }
}
