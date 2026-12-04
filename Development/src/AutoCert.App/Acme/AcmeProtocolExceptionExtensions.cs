using AutoCert.Acme;

namespace AutoCert.App.Acme;

// AcmeProtocolException has no (string message) constructor, so the Durable Task Worker
// Extension's exception marshaling across the isolated-worker/orchestrator boundary can't
// rehydrate it when it escapes an Activity function — it degrades to a
// DurableSerializationException that only ever shows up in Application Insights, while
// OrchestrationMetadata.FailureDetails.ErrorMessage (what GetOperation's Problem() actually
// returns to the web UI) ends up empty, surfacing as ASP.NET Core's generic "An error occurred
// while processing your request." Every Activity that calls into the ACME client must catch
// AcmeProtocolException and rethrow via ToActivityException() instead of letting it cross the
// boundary raw, so the real CA error (e.g. "Customer identifier does not exist") reaches
// the UI. InvalidOperationException is used because it already has a (string) constructor and is
// known to marshal correctly — see CheckIsReady's existing use of the same pattern.
internal static class AcmeProtocolExceptionExtensions
{
    public static InvalidOperationException ToActivityException(this AcmeProtocolException ex) =>
        new(
            $"ACME request failed ({(int)ex.StatusCode} {ex.StatusCode}" +
            (ex.Problem?.Type is { } type ? $", {type}" : "") +
            $"): {ex.Message}",
            ex);
}
