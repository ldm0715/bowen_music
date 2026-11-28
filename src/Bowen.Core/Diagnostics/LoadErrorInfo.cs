using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Bowen.Core.Api;

namespace Bowen.Core.Diagnostics;

/// <summary>
/// 面向界面的加载错误类别，决定统一错误页的图标与默认措辞。
/// </summary>
public enum LoadErrorKind
{
    /// <summary>一般加载失败或未知异常。</summary>
    Unknown,

    /// <summary>无法连上服务端（断网、DNS 失败、连接被拒、代理异常等）。</summary>
    Network,

    /// <summary>请求超时。</summary>
    Timeout,

    /// <summary>服务端返回 HTTP 异常或业务错误码。</summary>
    Server,
}

/// <summary>
/// 面向用户的结构化加载错误，用于统一渲染失败页面与查看详情弹窗。
/// </summary>
public sealed record LoadErrorInfo(
    LoadErrorKind Kind,
    string Title,
    string Summary,
    string? Code,
    string Reason,
    string DetailText)
{
    internal const string RequestMethodKey = "Bowen.RequestMethod";
    internal const string RequestUrlKey = "Bowen.RequestUrl";
    internal const string RequestPathKey = "Bowen.RequestPath";
    internal const string ElapsedMsKey = "Bowen.ElapsedMs";

    /// <summary>给失败页简要行展示的文本：有真实错误码时为「错误码 · 原因」，无错误码时只显示原因。</summary>
    public string BriefText => string.IsNullOrEmpty(Code) ? Reason : $"{Code} · {Reason}";

    /// <summary>把任意异常转换成面向用户的结构化错误，所有原文均已脱敏。</summary>
    public static LoadErrorInfo FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            TimeoutException timeout => Build(
                LoadErrorKind.Timeout,
                "请求超时",
                "服务器响应较慢，请稍后重试。",
                "TIMEOUT",
                "连接或等待响应超时",
                timeout),

            BodianMalformedResponseException malformed => Build(
                LoadErrorKind.Server,
                "服务响应异常",
                "服务器返回了无法解析的数据，请稍后重试。",
                $"API {malformed.RawCode}",
                "响应格式异常",
                malformed),

            BodianPayloadTooLargeException tooLarge => Build(
                LoadErrorKind.Server,
                "服务响应异常",
                "服务器返回的内容过大，请稍后重试。",
                null,
                "响应体积超出上限",
                tooLarge),

            BodianApiException api => BuildApiError(api),

            HttpRequestException http => BuildHttpError(http),

            SocketException socket => BuildSocketError(socket, socket),

            _ when FindInner<SocketException>(exception) is { } socket => BuildSocketError(socket, exception),

            _ => Build(
                LoadErrorKind.Unknown,
                "加载失败",
                "暂时无法加载内容，请重试。",
                exception.HResult != 0 ? $"0x{exception.HResult:X8}" : null,
                TrimReason(exception.Message, "发生未知错误"),
                exception),
        };
    }

    /// <summary>构造不带异常对象的通用失败信息（例如接口返回空对象）。</summary>
    public static LoadErrorInfo Create(
        LoadErrorKind kind,
        string title,
        string summary,
        string? code,
        string reason,
        string? detail = null)
    {
        var safeReason = LogRedactor.Redact(reason);
        var sb = new StringBuilder();
        sb.AppendLine($"发生时间：{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(code))
        {
            sb.AppendLine($"错误代码：{code}");
        }
        sb.AppendLine($"原因：{safeReason}");
        if (!string.IsNullOrWhiteSpace(detail))
        {
            sb.AppendLine();
            sb.Append(LogRedactor.Redact(detail));
        }

        return new LoadErrorInfo(kind, title, summary, code, safeReason, sb.ToString().TrimEnd());
    }

    private static LoadErrorInfo BuildApiError(BodianApiException api)
    {
        var code = $"API {api.RawCode}";
        var reason = !string.IsNullOrWhiteSpace(api.ServerMessage)
            ? TrimReason(api.ServerMessage, "服务端拒绝请求")
            : api.ErrorCode switch
            {
                BodianErrorCode.NeedAuth => "登录状态已失效",
                BodianErrorCode.SignInvalid => "请求签名校验失败",
                BodianErrorCode.MissingHeaders => "请求头缺失",
                _ => $"业务码 {api.RawCode}",
            };

        var title = api.ErrorCode == BodianErrorCode.NeedAuth ? "登录状态已失效" : "服务暂时不可用";
        var summary = api.ErrorCode == BodianErrorCode.NeedAuth
            ? "请重新登录后再试。"
            : "服务器暂时无法完成请求，请稍后重试。";

        return Build(LoadErrorKind.Server, title, summary, code, reason, api);
    }

    private static LoadErrorInfo BuildHttpError(HttpRequestException http)
    {
        if (http.StatusCode is { } status)
        {
            var numeric = (int)status;
            var code = $"HTTP {numeric}";
            var reason = DescribeHttpStatus(status);
            var title = numeric >= 500 ? "服务暂时不可用" : "请求失败";
            var summary = numeric >= 500
                ? "服务器暂时无法响应，请稍后重试。"
                : "请求未被服务器接受，请稍后重试。";
            return Build(LoadErrorKind.Server, title, summary, code, reason, http);
        }

        if (FindInner<SocketException>(http) is { } socket)
        {
            return BuildSocketError(socket, http);
        }

        var reasonText = http.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => "无法解析服务器地址",
            HttpRequestError.ConnectionError => "无法建立网络连接",
            HttpRequestError.SecureConnectionError => "安全连接握手失败",
            HttpRequestError.ProxyTunnelError => "代理连接失败",
            HttpRequestError.ResponseEnded => "连接提前中断",
            _ => TrimReason(http.Message, "网络连接异常"),
        };

        return Build(
            LoadErrorKind.Network,
            "网络连接失败",
            "无法连接到服务器，请检查网络设置后重试。",
            code: null,
            reasonText,
            http);
    }

    private static LoadErrorInfo BuildSocketError(SocketException socket, Exception root)
    {
        var numericCode = (int)socket.SocketErrorCode;
        var (code, reason) = socket.SocketErrorCode switch
        {
            SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => ($"WSA {numericCode}", "无法解析服务器地址"),
            SocketError.ConnectionRefused => ($"WSA {numericCode}", "目标服务器拒绝连接"),
            SocketError.TimedOut => ($"WSA {numericCode}", "网络连接超时"),
            SocketError.NetworkUnreachable or SocketError.NetworkDown => ($"WSA {numericCode}", "当前网络不可用"),
            SocketError.HostUnreachable => ($"WSA {numericCode}", "无法到达目标主机"),
            SocketError.ConnectionReset or SocketError.ConnectionAborted => ($"WSA {numericCode}", "网络连接被重置"),
            _ => ($"WSA {numericCode}", TrimReason(socket.Message, "底层网络错误")),
        };

        var kind = socket.SocketErrorCode == SocketError.TimedOut ? LoadErrorKind.Timeout : LoadErrorKind.Network;
        var title = kind == LoadErrorKind.Timeout ? "请求超时" : "网络连接失败";
        var summary = kind == LoadErrorKind.Timeout
            ? "服务器响应较慢，请稍后重试。"
            : "无法连接到服务器，请检查网络设置后重试。";

        return Build(kind, title, summary, code, reason, root);
    }

    private static LoadErrorInfo Build(
        LoadErrorKind kind,
        string title,
        string summary,
        string? code,
        string reason,
        Exception exception)
    {
        var safeReason = LogRedactor.Redact(reason);
        var detail = FormatExceptionDetail(code, exception);
        return new LoadErrorInfo(kind, title, summary, code, safeReason, detail);
    }

    private static string FormatExceptionDetail(string? code, Exception exception)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"发生时间：{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}");

        if (exception.Data[RequestMethodKey] is string method && exception.Data[RequestUrlKey] is string safeUrl)
        {
            sb.AppendLine($"请求地址：{method} {LogRedactor.Redact(safeUrl)}");
        }
        else if (exception is BodianApiException apiPath)
        {
            sb.AppendLine($"请求接口：{apiPath.Path}");
        }

        if (exception.Data[ElapsedMsKey] is long elapsedMs)
        {
            sb.AppendLine($"耗时：{elapsedMs} ms");
        }

        if (!string.IsNullOrWhiteSpace(code))
        {
            sb.AppendLine($"错误代码：{code}");
        }

        if (exception is HttpRequestException http)
        {
            if (http.StatusCode is { } status)
            {
                sb.AppendLine($"HTTP 状态：{(int)status} {status}");
            }
            if (http.HttpRequestError != HttpRequestError.Unknown)
            {
                sb.AppendLine($"请求阶段：{http.HttpRequestError}");
            }
        }

        if (FindInner<SocketException>(exception) is { } socket)
        {
            sb.AppendLine($"系统网络码：{socket.SocketErrorCode} ({(int)socket.SocketErrorCode})");
        }

        if (exception is BodianApiException api)
        {
            sb.AppendLine($"业务码：{api.RawCode} ({api.ErrorCode})");
            if (!string.IsNullOrWhiteSpace(api.RequestId))
            {
                sb.AppendLine($"请求 ID：{api.RequestId}");
            }
            if (!string.IsNullOrWhiteSpace(api.ServerMessage))
            {
                sb.AppendLine($"服务端消息：{LogRedactor.Redact(api.ServerMessage)}");
            }
            if (!string.IsNullOrWhiteSpace(api.RawBody))
            {
                var snippet = api.RawBody.Length > 400 ? api.RawBody[..400] + "…" : api.RawBody;
                sb.AppendLine($"响应片段：{snippet}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("异常链：");

        var depth = 0;
        for (var current = exception; current is not null && depth < 6; current = current.InnerException, depth++)
        {
            var indent = depth == 0 ? "" : "  -> ";
            var msg = LogRedactor.Redact(current.Message);
            sb.AppendLine($"{indent}{current.GetType().FullName}: {msg}");
        }

        var stack = ExtractStackTrace(exception);
        if (!string.IsNullOrWhiteSpace(stack))
        {
            sb.AppendLine();
            sb.AppendLine("调用栈：");
            sb.AppendLine(LogRedactor.Redact(stack));
        }

        return sb.ToString().TrimEnd();
    }

    private static string? ExtractStackTrace(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.StackTrace))
            {
                var lines = current.StackTrace
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Take(12);
                return string.Join(Environment.NewLine, lines);
            }
        }

        return null;
    }

    private static string DescribeHttpStatus(HttpStatusCode status) => (int)status switch
    {
        400 => "请求参数无效",
        401 => "未授权访问",
        403 => "访问被拒绝",
        404 => "请求的资源不存在",
        408 => "请求超时",
        429 => "请求过于频繁",
        500 => "服务器内部错误",
        502 => "网关错误",
        503 => "服务暂时不可用",
        504 => "网关超时",
        _ => $"HTTP {(int)status} {status}",
    };

    private static string TrimReason(string? message, string fallback)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return fallback;
        }

        var firstLine = message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        if (string.IsNullOrWhiteSpace(firstLine))
        {
            return fallback;
        }

        return firstLine.Length > 72 ? firstLine[..72] + "…" : firstLine;
    }

    private static T? FindInner<T>(Exception exception)
        where T : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }
}
