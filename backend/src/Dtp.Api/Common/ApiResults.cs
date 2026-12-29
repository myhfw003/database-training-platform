using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Dtp.Api.Common;

/// <summary>统一错误响应：{ errorCode, message }（08 §3.1 第 4 条，中文消息 + 结构化 errorCode）。</summary>
public static class ApiResults
{
    public static IResult Error(int statusCode, string errorCode, string message) =>
        Results.Json(new ErrorBody(errorCode, message), statusCode: statusCode);

    public static IResult BadRequest(string errorCode, string message) => Error(StatusCodes.Status400BadRequest, errorCode, message);
    public static IResult Unauthorized(string errorCode, string message) => Error(StatusCodes.Status401Unauthorized, errorCode, message);
    public static IResult Forbidden(string errorCode, string message) => Error(StatusCodes.Status403Forbidden, errorCode, message);
    public static IResult NotFound(string errorCode, string message) => Error(StatusCodes.Status404NotFound, errorCode, message);
    public static IResult Conflict(string errorCode, string message) => Error(StatusCodes.Status409Conflict, errorCode, message);

    public static Task WriteErrorAsync(HttpContext ctx, int statusCode, string errorCode, string message, IOptions<JsonOptions>? jsonOptions = null)
    {
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        var options = jsonOptions?.Value.SerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(new ErrorBody(errorCode, message), options));
    }
}

public sealed record ErrorBody(string ErrorCode, string Message);
