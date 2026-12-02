namespace TJRitzs.UnreleasedCollectionManager.Core;

public static class LinkClassification
{
    public static LinkStatus FromHttpStatus(int statusCode) => statusCode switch
    {
        >= 200 and < 400 => LinkStatus.Alive,
        404 or 410 => LinkStatus.Dead,
        401 or 403 or 429 => LinkStatus.Blocked,
        >= 500 => LinkStatus.Error,
        _ => LinkStatus.Error
    };

    public static string Describe(LinkStatus status) => status switch
    {
        LinkStatus.Alive => "Alive",
        LinkStatus.Dead => "Dead link",
        LinkStatus.Blocked => "Blocked — check in browser",
        LinkStatus.Error => "Check failed",
        _ => "Not checked"
    };
}
