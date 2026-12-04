using System.Net;

using AutoCert.Acme;
using AutoCert.Acme.Models;
using AutoCert.App.Acme;

using Xunit;

namespace AutoCert.App.Tests;

public sealed class AcmeProtocolExceptionExtensionsTests
{
    [Fact]
    public void ToActivityException_IncludesStatusCodeProblemTypeAndDetail()
    {
        var problem = new AcmeProblemDetails
        {
            Type = new AcmeProblemType("urn:example:error:customerIdentifierDoesNotExist"),
            Detail = "Customer identifier does not exist | rqid:TCRcbmt5eA5sit_EzInZMg"
        };
        var acmeException = new AcmeProtocolException(
            HttpStatusCode.BadRequest,
            problem.Detail,
            requestUri: new Uri("https://acme.example.com/acme/new-account"),
            problem: problem);

        var result = acmeException.ToActivityException();

        Assert.Contains("400", result.Message);
        Assert.Contains(nameof(HttpStatusCode.BadRequest), result.Message);
        Assert.Contains("urn:example:error:customerIdentifierDoesNotExist", result.Message);
        Assert.Contains("Customer identifier does not exist | rqid:TCRcbmt5eA5sit_EzInZMg", result.Message);
        Assert.Same(acmeException, result.InnerException);
    }

    [Fact]
    public void ToActivityException_WithoutProblem_OmitsProblemTypeButKeepsMessage()
    {
        var acmeException = new AcmeProtocolException(HttpStatusCode.ServiceUnavailable, "The ACME server did not return an account URL.");

        var result = acmeException.ToActivityException();

        Assert.Contains("503", result.Message);
        Assert.Contains("The ACME server did not return an account URL.", result.Message);
    }
}
