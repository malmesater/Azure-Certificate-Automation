namespace AutoCert.App.Options;

// Where this deployment looks for newer releases: either a release storage account (the
// StorageAccountName/ContainerName pair, written by Release.ps1) or a public repository's GitHub
// Releases (GitHubRepository). deploy/bot/azuredeploy.bicep sets one or the other from
// release.settings.json's "source".
public class ReleaseOptions
{
    public string? StorageAccountName { get; set; }
    public string? ContainerName { get; set; }

    // "owner/name" of a public repository whose latest GitHub Release is the newest version.
    // Takes precedence over the storage account when both are set.
    public string? GitHubRepository { get; set; }

    // Which release channel this deployment tracks ("preview" or "stable"), set by
    // deploy/bot/azuredeploy.bicep's channel parameter (Phase 35). ContainerName above already
    // points at the channel-correct container, so this is only used for clearer log/notification
    // text — absent on deployments from before this existed, which only ever tracked stable.
    public string? Channel { get; set; }
}
