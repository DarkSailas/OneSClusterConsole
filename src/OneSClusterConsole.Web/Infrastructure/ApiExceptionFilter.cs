using System.Net.Sockets;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using OneSClusterConsole.Core.Models;
using OneSClusterConsole.Ras.Protocol;

namespace OneSClusterConsole.Web.Infrastructure;

/// <summary>Ответ API об ошибке. Code = credentials_required означает: показать форму ввода учётных данных для Scope.</summary>
public sealed record ApiError(string Code, string Message, string? Scope = null);

/// <summary>Переводит исключения консоли и RAS в HTTP-ответы с понятным текстом.</summary>
public sealed class ApiExceptionFilter(ILogger<ApiExceptionFilter> logger) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var (status, error) = context.Exception switch
        {
            // 409, а не 401: 401 браузер воспринял бы как запрос входа Windows.
            CredentialsRequiredException ex => (StatusCodes.Status409Conflict, new ApiError("credentials_required", ex.Message, ex.Scope.ToString())),
            DiscoveryAlreadyRunningException ex => (StatusCodes.Status409Conflict, new ApiError("already_running", ex.Message)),
            UnauthorizedAccessException ex => (StatusCodes.Status403Forbidden, new ApiError("forbidden", ex.Message)),
            KeyNotFoundException ex => (StatusCodes.Status404NotFound, new ApiError("not_found", ex.Message)),
            RasServerException ex when ex.HasActiveInfobaseConnections => (StatusCodes.Status409Conflict, new ApiError("infobase_connections_active", ex.Message)),
            RasServerException ex => (StatusCodes.Status422UnprocessableEntity, new ApiError("cluster_error", ex.Message)),
            ServiceControlException ex => (StatusCodes.Status502BadGateway, new ApiError("service_error", ex.Message)),
            TimeoutException ex => (StatusCodes.Status504GatewayTimeout, new ApiError("timeout", ex.Message)),
            SocketException ex => (StatusCodes.Status502BadGateway, new ApiError("unreachable", $"Нет соединения с RAS: {ex.Message}")),
            IOException ex => (StatusCodes.Status502BadGateway, new ApiError("unreachable", $"Соединение с RAS разорвано: {ex.Message}")),
            RasProtocolException ex => (StatusCodes.Status502BadGateway, new ApiError("protocol_error", $"Ошибка протокола RAS: {ex.Message}")),
            // Соединение закрыто пулом по простою прямо во время запроса — повтор откроет новое.
            ObjectDisposedException => (StatusCodes.Status503ServiceUnavailable, new ApiError("retry", "Соединение с RAS было закрыто, повторите действие.")),
            ArgumentException or FormatException or InvalidOperationException => (StatusCodes.Status400BadRequest, new ApiError("bad_request", context.Exception.Message)),
            _ => (0, null!),
        };

        if (status == 0)
        {
            return; // необработанные ошибки — стандартный конвейер (500 + лог)
        }

        if (status >= 500 || context.Exception is RasProtocolException)
        {
            logger.LogWarning(context.Exception, "Ошибка запроса {Path}", context.HttpContext.Request.Path);
        }

        context.Result = new ObjectResult(error) { StatusCode = status };
        context.ExceptionHandled = true;
    }
}
