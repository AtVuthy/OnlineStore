using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Leave this page's changes out of the activity log (e.g. chat messages, which are kept in the chat itself).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SkipActivityLogAttribute : Attribute;

/// <summary>
/// Writes one activity-log line for every change (POST) made in the admin area: who, when, which page and button,
/// which record, the message the admin saw, and the values sent (secrets left out).
/// </summary>
public class ActivityLogFilter(IServiceScopeFactory scopes, ILogger<ActivityLogFilter> logger) : IAsyncActionFilter
{
    public const int DetailsMax = 1000;
    private static readonly string[] SecretWords = ["password", "token", "secret", "apikey", "__"];

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        var http = context.HttpContext;
        if (!HttpMethods.IsPost(http.Request.Method)) return;
        if (!string.Equals(context.RouteData.Values["area"] as string, "Admin", StringComparison.OrdinalIgnoreCase)) return;
        if (context.ActionDescriptor is not ControllerActionDescriptor action) return;
        if (action.ControllerTypeInfo.IsDefined(typeof(SkipActivityLogAttribute), true) || action.MethodInfo.IsDefined(typeof(SkipActivityLogAttribute), true)) return;
        if (executed.Exception is not null && !executed.ExceptionHandled) return;   // the error page / log covers it
        if (http.User.Identity?.IsAuthenticated != true) return;

        try
        {
            var tempData = (context.Controller as Controller)?.TempData;
            var error = tempData?.Peek("Error") as string;
            var success = tempData?.Peek("Success") as string ?? tempData?.Peek("Warning") as string;
            var refused = error is not null || !context.ModelState.IsValid || executed.Result is StatusCodeResult { StatusCode: >= 400 } or ObjectResult { StatusCode: >= 400 };
            var entry = new AdminAction
            {
                UserId = http.User.FindFirstValue(ClaimTypes.NameIdentifier),
                UserName = Cut(http.User.Identity?.Name, 200) ?? "",
                Section = Cut(action.ControllerName, 60),
                Action = Cut(action.ActionName, 60),
                EntityId = Cut(context.RouteData.Values["id"]?.ToString() ?? First(http, "id", "orderId", "productId", "userId", "returnId", "conversationId"), 100),
                Summary = Cut(error ?? success, 500),
                Details = await DetailsAsync(http),
                Succeeded = !refused,
                IpAddress = Cut(http.Connection.RemoteIpAddress?.ToString(), 64)
            };
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = entry.UserId is null ? null : await db.Users.AsNoTracking().Where(u => u.Id == entry.UserId).Select(u => new { u.FullName, u.Email }).FirstOrDefaultAsync();
            if (user is not null) entry.UserName = Cut($"{user.FullName} <{user.Email}>", 200)!;
            db.AdminActions.Add(entry);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not write the activity log");   // never break the admin's change because of the log
        }
    }

    private static string? First(HttpContext http, params string[] names)
    {
        if (!http.Request.HasFormContentType) return null;
        foreach (var n in names)
            if (http.Request.Form.TryGetValue(n, out var v) && !string.IsNullOrWhiteSpace(v)) return v.ToString();
        return null;
    }

    public static bool IsSecret(string name) =>
        SecretWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static async Task<string?> DetailsAsync(HttpContext http)
    {
        if (!http.Request.HasFormContentType) return null;
        var form = await http.Request.ReadFormAsync();
        var sb = new StringBuilder();
        foreach (var (k, v) in form)
        {
            if (IsSecret(k)) continue;
            var value = string.Join(", ", v.Where(x => !string.IsNullOrEmpty(x)));
            if (value.Length == 0) continue;
            if (value.Length > 120) value = value[..120] + "…";
            sb.Append(k).Append(" = ").Append(value).Append("; ");
        }
        foreach (var f in form.Files) sb.Append(f.Name).Append(" = [file ").Append(f.FileName).Append("]; ");
        return Cut(sb.ToString().TrimEnd(' ', ';'), DetailsMax);
    }

    private static string? Cut(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length <= max ? s : s[..max];
}
