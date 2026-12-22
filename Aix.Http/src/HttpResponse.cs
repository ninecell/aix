using System.Net;
using System.Text;
using System.Text.Json;
using Aix.Core;

namespace Aix.Http;

// 服务只返回响应数据，连接和输出流由 HttpServer 管理。
public sealed class HttpResponse(HttpStatusCode status = HttpStatusCode.OK) : IResponse
{
    private Dictionary<string, string>? _headers;
    private byte[] _body = [];
    private string _contentType = "application/octet-stream";

    public HttpStatusCode Status { get; init; } = status;

    public string ContentType
    {
        get => _contentType;
        private init => _contentType = value;
    }

    public byte[] Body
    {
        get => _body;
        init => _body = value;
    }

    public IReadOnlyDictionary<string, string> Headers =>
        _headers?.AsReadOnly() ?? System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;

    public static HttpResponse Json<T>(T data, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponse(status)
        {
            ContentType = "application/json; charset=utf-8",
            Body = JsonSerializer.SerializeToUtf8Bytes(data)
        };
    }

    public static HttpResponse Text(string text, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponse(status).WithBody(text);
    }

    public static HttpResponse Error(HttpStatusCode status, string message)
    {
        return Json(new { Error = message }, status);
    }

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

    // 替换正文时一并设置内容类型；需要覆盖默认类型时传入 contentType。
    public HttpResponse WithBody(string body, string? contentType = null)
    {
        return WithBody(Encoding.UTF8.GetBytes(body), contentType ?? "text/plain; charset=utf-8");
    }

    public HttpResponse WithBody(object value, string? contentType = null)
    {
        return WithBody(JsonSerializer.SerializeToUtf8Bytes(value), contentType ?? "application/json; charset=utf-8");
    }

    public HttpResponse WithBody(byte[] body, string? contentType = null)
    {
        _body = body;
        _contentType = contentType ?? "application/octet-stream";
        return this;
    }
}
