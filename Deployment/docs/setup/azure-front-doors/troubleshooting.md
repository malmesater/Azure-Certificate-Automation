# Front Door / CDN Profiles — Troubleshooting

Same general issues as [App Services](../app-services/troubleshooting.md), plus:

| Issue | Solution |
| --- | --- |
| **"Endpoint not found"** | Verify the endpoint name (from the Front Door → Endpoints page) |
| **"Route not found"** | Verify the route name (from the Front Door → Routes page) |
| **Custom domain validation fails** | Check DNS propagation; wait a few minutes |
| **Distribution fails with "Permission denied"** | Grant the bot `CDN Profile Contributor` on the profile — see [`access.md`](access.md) |

## See Also

- [Setup Guides Index](../README.md) — general troubleshooting for permissions issues
- [Troubleshooting](../../troubleshooting/README.md) — repo-wide troubleshooting guide
