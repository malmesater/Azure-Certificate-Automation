namespace AutoCert.App.Notifications;

internal class SlackPayloadBuilder : IWebhookPayloadBuilder
{
    public object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = "A new certificate has been issued.",
                    color = "good",
                    fields = new object[]
                    {
                        new
                        {
                            title = "Certificate Name",
                            value= certificateName,
                            @short = true
                        },
                        new
                        {
                            title = "Expiration Date",
                            value = expirationDate,
                            @short = true
                        },
                        new
                        {
                            title = "ACME Endpoint",
                            value = acmeEndpoint,
                            @short = true
                        },
                        new
                        {
                            title = "DNS Names",
                            value = string.Join("\n", dnsNames)
                        }
                    }
                }
            }
        };
    }

    public object BuildFailed(string certificateName, IEnumerable<string> dnsNames)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = "Failed to issue a new certificate.",
                    color = "danger",
                    fields = new object[]
                    {
                        new
                        {
                            title = "Certificate Name",
                            value= certificateName,
                            @short = true
                        },
                        new
                        {
                            title = "DNS Names",
                            value = string.Join("\n", dnsNames)
                        }
                    }
                }
            }
        };
    }

    public object BuildUpdateAvailable(string currentVersion, string latestVersion)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = "A newer version of AutoCert is available.",
                    color = "warning",
                    fields = new object[]
                    {
                        new
                        {
                            title = "Current Version",
                            value = currentVersion,
                            @short = true
                        },
                        new
                        {
                            title = "Latest Version",
                            value = latestVersion,
                            @short = true
                        }
                    }
                }
            }
        };
    }

    public object BuildCredentialRotated(string displayName, string objectId, DateTimeOffset? newExpiresAtUtc)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = "An Entra ID credential has been rotated.",
                    color = "good",
                    fields = new object[]
                    {
                        new
                        {
                            title = "Display Name",
                            value = displayName,
                            @short = true
                        },
                        new
                        {
                            title = "Object Id",
                            value = objectId,
                            @short = true
                        },
                        new
                        {
                            title = "New Expiration",
                            value = newExpiresAtUtc,
                            @short = true
                        }
                    }
                }
            }
        };
    }

    public object BuildCredentialRotationFailed(string displayName, string objectId, string error)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = "Failed to rotate an Entra ID credential.",
                    color = "danger",
                    fields = new object[]
                    {
                        new
                        {
                            title = "Display Name",
                            value = displayName,
                            @short = true
                        },
                        new
                        {
                            title = "Object Id",
                            value = objectId,
                            @short = true
                        },
                        new
                        {
                            title = "Error",
                            value = error
                        }
                    }
                }
            }
        };
    }

    public object BuildTest(string message)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = $"Test message: {message}",
                    color = "good"
                }
            }
        };
    }

    public object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error)
    {
        return new
        {
            username = "AutoCert",
            attachments = new[]
            {
                new
                {
                    text = "Failed to update the certificate on an automation target.",
                    color = "danger",
                    fields = new object[]
                    {
                        new
                        {
                            title = "Certificate",
                            value = certificateName,
                            @short = true
                        },
                        new
                        {
                            title = "Target",
                            value = $"{targetName} ({targetType})",
                            @short = true
                        },
                        new
                        {
                            title = "Error",
                            value = error
                        }
                    }
                }
            }
        };
    }
}
