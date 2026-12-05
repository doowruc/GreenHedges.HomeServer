using System.Diagnostics;

namespace GreenHedges.HomeServer.Common.Web.Hosting;

/// <summary>
/// What the Error page shows, to find what went wrong in the logs: the request's trace id, which ASP.NET's log of the
/// unhandled exception carries (in Grafana, on the server), else its request id.
/// </summary>
public static class ErrorReference
{
    public static string For(HttpContext http) => Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier;
}
