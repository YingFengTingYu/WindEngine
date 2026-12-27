namespace WindEngine.Platforms.BilibiliToy;

/// <summary>
/// Bilibili Toy methods exposed to the browser entry assembly by Bootsharp.
/// Structured inputs and results use the official SDK's JSON format. Availability is host-specific.
/// Calls requiring consent or a user gesture must originate from a player action.
/// </summary>
public interface IToyBridge
{
    Task<bool> IsSupported(string ability);
    Task<bool> IsFollowingAuthor();
    /// <summary>Compare SDK profiles after an explicit user action. A display hint, not proof of identity.</summary>
    Task<bool> IsCurrentUserAuthor();
    Task<string> GetAuthorRelation();
    Task<string> GetAuthorProfile();
    Task<string> GetAuthorVideos(string requestJson);
    Task<string> GetAuthorVideoRange(string requestJson);
    Task<string> GetVideoUserActions(string requestJson);
    Task<string> GetAnnualReport(string edition);
    Task<string> GetUserProfile();
    Task<string> GetIdentityToken();
    Task<string> GetTribeeMembership(int tribeeId);
    Task<string> GetChargeUnlock(int minPrice);
    Task OpenChargePanel(int minPrice);

    Task<string> GetCloudStorage(string keysJson);
    Task SetCloudStorage(string itemsJson);
    Task RemoveCloudStorage(string keysJson);
    Task<string> GetSharedStorage(string storageId, string keysJson);
    Task SetSharedStorage(string storageId, string itemsJson);
    Task RemoveSharedStorage(string storageId, string keysJson);

    /// <summary>Returns the player's new all-time best. Use boards 1 to 5 and integer scores from -16777216 to 16777215.</summary>
    Task<int> SubmitScore(int board, int score, string scoreNote = "");
    Task<string> GetRankList(int board, string period, int limit);
    Task<string> GetRankInfo(int board, string period, int limit);
    Task<string> GetMyRank(int board, string period);
    Task ClearScore(int board);

    /// <summary>Only "ok" authorizes display. "rejected" and "unavailable" do not.</summary>
    Task<string> CheckInputSafety(string text, string scene = "");
    Task Navigate(string type, string id);
    Task Share(string path = "index.html");
    Task<string> GetQrCode(string path = "index.html", int size = 320);
    Task SharePicture(string imageJson);
    Task<string> SaveImageToAlbum(string imageJson);
    Task<string> SaveMediaToAlbum(string mediaJson);
    Task CloseBrowser();
    Task<string> GetContainerState();
    Task SetContainerMode(string modeJson);
    Task<string> GetPlayerState();
    Task SetPlayerState(string stateJson);
    Task<string> LlmChat(string requestJson);
}
