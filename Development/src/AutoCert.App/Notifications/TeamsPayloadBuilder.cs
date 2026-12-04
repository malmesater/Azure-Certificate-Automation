namespace AutoCert.App.Notifications;

internal class TeamsPayloadBuilder : IWebhookPayloadBuilder
{
    public object BuildCompleted(string certificateName, DateTimeOffset? expirationDate, IEnumerable<string> dnsNames, string acmeEndpoint)
    {
        return new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = "A new certificate has been issued.",
                                wrap = true
                            },
                            new
                            {
                                type = "FactSet",
                                facts = new object[]
                                {
                                    new
                                    {
                                        title = "Certificate Name",
                                        value = certificateName
                                    },
                                    new
                                    {
                                        title = "Expiration Date",
                                        value = expirationDate
                                    },
                                    new
                                    {
                                        title = "ACME Endpoint",
                                        value = acmeEndpoint
                                    },
                                    new
                                    {
                                        title = "DNS Names",
                                        value = string.Join("\n", dnsNames)
                                    }
                                }
                            }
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
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = "Failed to issue a new certificate.",
                                wrap = true
                            },
                            new
                            {
                                type = "FactSet",
                                facts = new object[]
                                {
                                    new
                                    {
                                        title = "Certificate Name",
                                        value = certificateName
                                    },
                                    new
                                    {
                                        title = "DNS Names",
                                        value = string.Join("\n", dnsNames)
                                    }
                                }
                            }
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
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = "A newer version of AutoCert is available.",
                                wrap = true
                            },
                            new
                            {
                                type = "FactSet",
                                facts = new object[]
                                {
                                    new
                                    {
                                        title = "Current Version",
                                        value = currentVersion
                                    },
                                    new
                                    {
                                        title = "Latest Version",
                                        value = latestVersion
                                    }
                                }
                            }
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
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = "An Entra ID credential has been rotated.",
                                wrap = true
                            },
                            new
                            {
                                type = "FactSet",
                                facts = new object[]
                                {
                                    new
                                    {
                                        title = "Display Name",
                                        value = displayName
                                    },
                                    new
                                    {
                                        title = "Object Id",
                                        value = objectId
                                    },
                                    new
                                    {
                                        title = "New Expiration",
                                        value = newExpiresAtUtc
                                    }
                                }
                            }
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
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = "Failed to rotate an Entra ID credential.",
                                wrap = true
                            },
                            new
                            {
                                type = "FactSet",
                                facts = new object[]
                                {
                                    new
                                    {
                                        title = "Display Name",
                                        value = displayName
                                    },
                                    new
                                    {
                                        title = "Object Id",
                                        value = objectId
                                    },
                                    new
                                    {
                                        title = "Error",
                                        value = error
                                    }
                                }
                            }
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
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = $"Test message: {message}",
                                wrap = true
                            }
                        }
                    }
                }
            }
        };
    }

    public object BuildAutomationFailed(string certificateName, string targetType, string targetName, string error)
    {
        return new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        body = new object[]
                        {
                            new
                            {
                                type = "TextBlock",
                                text = "Failed to update the certificate on an automation target.",
                                wrap = true
                            },
                            new
                            {
                                type = "FactSet",
                                facts = new object[]
                                {
                                    new
                                    {
                                        title = "Certificate",
                                        value = certificateName
                                    },
                                    new
                                    {
                                        title = "Target",
                                        value = $"{targetName} ({targetType})"
                                    },
                                    new
                                    {
                                        title = "Error",
                                        value = error
                                    }
                                }
                            }
                        }
                    }
                }
            }
        };
    }
}
