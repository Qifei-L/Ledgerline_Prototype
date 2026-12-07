using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api;

/// Unified locking, domain error mapping, and persistence wrapper shared by all Minimal API endpoints.
public static class ApiExecutor
{
    public static IResult Read(GlBook gl, Func<object> query)
    {
        lock (gl)
        {
            try
            {
                return Results.Ok(query());
            }
            catch (ArgumentException e)
            {
                return Results.BadRequest(new { error = e.Message });
            }
            catch (FormatException e)
            {
                return Results.BadRequest(new { error = e.Message });
            }
        }
    }

    public static IResult Write(GlBook gl, Func<object> command)
    {
        lock (gl)
        {
            var result = Read(gl, command);
            gl.Save();
            return result;
        }
    }
}
