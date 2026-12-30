using System.Net;
using System.Text;
using System.Text.Json;
using Aix.Core;

namespace Aix.Http;

// 描述发给客户端的响应，包括状态码、响应头和正文。
// 说明：连接和输出流由 HttpServer 管理。
// 注意：WithHeader 和 WithBody 都修改并返回当前响应，交给服务器后不要再修改响应或正文字节数组。
public sealed class HttpResponse(HttpStatusCode status = HttpStatusCode.OK) : IResponse
{
    private Dictionary<string, string>? _headers;
    private byte[] _body = [];
    private string _contentType = "application/octet-stream";

    // 发给客户端的状态码，默认为 200。
    public HttpStatusCode Status { get; init; } = status;

    // 正文的媒体类型，默认按二进制数据发送。
    public string ContentType
    {
        get => _contentType;
        private init => _contentType = value;
    }

    // 要发送的正文字节，默认为空。
    // 注意：直接保留传入的数组，不复制内容。
    public byte[] Body
    {
        get => _body;
        init => _body = value;
    }

    // 额外响应头的只读视图，不含单独保存的内容类型。
    public IReadOnlyDictionary<string, string> Headers =>
        _headers?.AsReadOnly() ?? System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;

    // 将数据序列化为 JSON（JavaScript Object Notation）响应。
    public static HttpResponse Json<T>(T data, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponse(status)
        {
            ContentType = "application/json; charset=utf-8",
            Body = JsonSerializer.SerializeToUtf8Bytes(data)
        };
    }

    // 创建纯文本响应。
    public static HttpResponse Text(string text, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponse(status).WithBody(text);
    }

    // 创建指定状态码的错误响应，JSON 正文的 Error 字段保存错误消息。
    public static HttpResponse Error(HttpStatusCode status, string message)
    {
        return Json(new { Error = message }, status);
    }

    // 设置或替换响应头并返回当前响应，字段名不区分大小写。
    // 说明：设置 Content-Type 会更新 ContentType，后续调用 WithBody 会重新指定内容类型。
    // 注意：Content-Length、Transfer-Encoding 和 Connection 由服务器管理，尝试设置会抛出 ArgumentException。
    public HttpResponse WithHeader(string key, string value)
    {
        // 响应体可能在设置头部之后才确定，长度和传输方式不能由两处同时指定。
        if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Connection", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Header '{key}' is managed by the HTTP server.", nameof(key));

        if (key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
        {
            _contentType = value;
        }
        else
        {
            _headers ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _headers[key] = value;
        }

        return this;
    }

    // 用字符串替换正文，默认按纯文本发送。
    // 注意：contentType 只改变响应头中的类型声明，正文始终使用 UTF-8（Unicode Transformation Format, 8-bit）编码。
    public HttpResponse WithBody(string body, string? contentType = null)
    {
        return WithBody(Encoding.UTF8.GetBytes(body), contentType ?? "text/plain; charset=utf-8");
    }

    // 将对象序列化为 JSON 后替换正文。
    // 注意：指定 contentType 不会改变序列化方式。
    public HttpResponse WithBody(object value, string? contentType = null)
    {
        return WithBody(JsonSerializer.SerializeToUtf8Bytes(value), contentType ?? "application/json; charset=utf-8");
    }

    // 直接用给定字节数组替换正文，默认按二进制数据发送。
    public HttpResponse WithBody(byte[] body, string? contentType = null)
    {
        _body = body;
        _contentType = contentType ?? "application/octet-stream";
        return this;
    }
}
