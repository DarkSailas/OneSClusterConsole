namespace OneSClusterConsole.Web.Security;

/// <summary>
/// Защита от CSRF при Windows-аутентификации: браузер подставляет учётную запись пользователя в любой запрос,
/// включая отправленный чужой страницей. Изменяющие запросы к API обязаны нести заголовок
/// <see cref="HeaderName"/>; чужая страница не может его добавить без CORS-предзапроса, а CORS не включён.
/// </summary>
public sealed class AntiForgeryHeaderMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-OneSCC-Request";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        bool unsafeMethod = !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method));
        if (unsafeMethod && request.Path.StartsWithSegments("/api") && !request.Headers.ContainsKey(HeaderName))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { code = "csrf", message = $"Запрос без заголовка {HeaderName} отклонён." }, context.RequestAborted);
            return;
        }
        await next(context);
    }
}
