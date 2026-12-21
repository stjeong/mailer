using MailClient.Models;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MimeKit.Utils;
using MailFolder = MailClient.Models.MailFolder;

namespace MailClient.Services;

/// <param name="Downloaded">서버에서 받은 보낸 메일 수 (다른 기기에서 보낸 메일)</param>
/// <param name="Uploaded">서버의 보낸 편지함에 저장한 메일 수</param>
/// <param name="Error">저장하지 못한 메일의 마지막 오류 (다음에 다시 시도, 없으면 null)</param>
public sealed record SentSyncResult(int Downloaded, int Uploaded, string? Error);

/// <summary>
/// IMAP 서버의 보낸 편지함 ↔ 로컬 Sent Items.
/// <list type="bullet">
/// <item>받기: 새로 생긴 메일의 머리글을 먼저 조회해 로컬에 이미 있는 메일(이 프로그램에서 보낸 것)은 서버 위치만 기록하고,
///   없는 메일만 내려받습니다. 처음에는 최근 InitialSyncLimit 개만 봅니다.</item>
/// <item>올리기: 이 프로그램에서 보낸 메일이 서버에 없으면 저장합니다. SMTP 로 보낸 메일을 직접 저장하는 서버가 있으므로
///   보낸 뒤 <see cref="SentUploadDelay"/> 만큼 기다렸다가 확인합니다.</item>
/// </list>
/// </summary>
public partial class MailService
{
    /// <summary>보낸 메일을 서버가 스스로 저장할 때까지 기다리는 시간</summary>
    public static readonly TimeSpan SentUploadDelay = TimeSpan.FromSeconds(15);

    // 보내면서 Message-ID 를 바꾸는 서버가 원래 값을 남기는 머리글
    private static readonly string[] OriginalMessageIdHeaders = ["X-Microsoft-Original-Message-ID", "X-Google-Original-Message-ID"];

    private readonly HashSet<string> _noSentFolderLogged = [];

    public async Task<SentSyncResult> SyncSentAsync(MailAccount account, CancellationToken ct)
    {
        if (account.Protocol != IncomingProtocol.Imap) return new(0, 0, null);
        var gate = SyncLock(account.Id);
        await gate.WaitAsync(ct);
        try
        {
            using var client = new ImapClient();
            await client.ConnectAsync(account.IncomingHost, account.IncomingPort, account.IncomingSecurity, ct);
            await AuthenticateAsync(client, account, ct);

            var sent = await GetTargetFolderAsync(new SyncSession(client, 0), MailFolder.SentItems, ct);
            if (sent == null || SameFolder(sent, client.Inbox))
            {
                if (_noSentFolderLogged.Add(account.Id)) Log.Write($"[{account.EmailAddress}] no Sent folder found on server");
                await client.DisconnectAsync(true, ct);
                return new(0, 0, null);
            }
            await sent.OpenAsync(FolderAccess.ReadOnly, ct);

            // 받기를 먼저: 서버가 저장해 둔 메일은 여기서 로컬 메일과 연결돼 올리기 대상에서 빠짐
            int downloaded = await DownloadSentAsync(account, sent, ct);
            var (uploaded, error) = await UploadSentAsync(account, client, sent, ct);

            await client.DisconnectAsync(true, ct);
            if (downloaded + uploaded > 0)
                Log.Write($"Sent sync [{account.EmailAddress}] '{sent.FullName}': {downloaded} downloaded, {uploaded} uploaded");
            return new(downloaded, uploaded, error);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<int> DownloadSentAsync(MailAccount account, IMailFolder sent, CancellationToken ct)
    {
        var state = _store.GetSyncState(account.Id);
        IList<UniqueId> uids;
        if (state.SentUidValidity == 0 || state.SentUidValidity != sent.UidValidity || state.SentFolder != sent.FullName)
        {
            // 최초 동기화 (또는 서버 폴더가 바뀜): 최근 N 개만
            var all = (await sent.SearchAsync(SearchQuery.All, ct)).OrderBy(u => u.Id).ToList();
            uids = all.Skip(Math.Max(0, all.Count - Math.Max(1, account.InitialSyncLimit))).ToList();
            state.SentFolder = sent.FullName;
            state.SentUidValidity = sent.UidValidity;
            state.SentLastUid = uids.Count > 0 ? uids[0].Id - 1 : 0;   // 도중에 끊겨도 더 오래된 메일까지 받지 않도록
            _store.SaveSyncState(account.Id);
        }
        else
        {
            var range = new UniqueIdRange(new UniqueId(state.SentLastUid + 1), UniqueId.MaxValue);
            uids = (await sent.SearchAsync(SearchQuery.Uids(range), ct)).Where(u => u.Id > state.SentLastUid).ToList();
        }
        if (uids.Count == 0) return 0;

        var request = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope)
        {
            Headers = new HeaderSet(["Message-ID", .. OriginalMessageIdHeaders])
        };
        var summaries = await sent.FetchAsync(uids, request, ct);

        int added = 0;
        try
        {
            foreach (var s in summaries.OrderBy(s => s.UniqueId.Id))
            {
                ct.ThrowIfCancellationRequested();
                var uid = s.UniqueId;
                if (!LinkExisting(s, uid))
                {
                    try
                    {
                        var message = await sent.GetMessageAsync(uid, ct);
                        // 내려받는 동안 같은 메일이 로컬에 저장됐을 수 있으므로 다시 확인
                        if (!LinkExisting(s, uid))
                        {
                            var item = _store.Add(account.Id, message, MailFolder.SentItems, "imap:" + uid.Id, isRead: true, notify: false);
                            _store.UpdateServerLocation(item.Id, sent.FullName, uid.Id, sent.UidValidity);
                            added++;
                        }
                    }
                    catch (MessageNotFoundException) { /* 그사이 서버에서 지워짐 */ }
                }
                state.SentLastUid = uid.Id;
                _store.SaveSyncState(account.Id);
            }
        }
        finally
        {
            if (added > 0) _store.NotifyChanged(account.Id);
        }
        return added;

        bool LinkExisting(IMessageSummary s, UniqueId uid)
        {
            var ids = new List<string>();
            foreach (var name in (string[])["Message-ID", .. OriginalMessageIdHeaders])
                if (s.Headers?[name] is { } value && !string.IsNullOrWhiteSpace(value))
                    ids.Add(MimeUtils.ParseMessageId(value) ?? value.Trim().Trim('<', '>'));
            var to = s.Envelope is { } e ? MailStore.FormatAddresses(e.To) : "";
            return _store.LinkSentCopy(account.Id, ids, s.Envelope?.Subject ?? "", s.Envelope?.Date, to, sent.FullName, uid.Id, sent.UidValidity);
        }
    }

    private async Task<(int Uploaded, string? Error)> UploadSentAsync(MailAccount account, ImapClient client, IMailFolder sent, CancellationToken ct)
    {
        int uploaded = 0;
        string? error = null;
        foreach (var item in _store.GetPendingSentUploads(account.Id, DateTimeOffset.Now - SentUploadDelay))
        {
            ct.ThrowIfCancellationRequested();
            if (ServerSavesSentMail(account, client))
            {
                // 늦게 저장되더라도 다음 받기 때 로컬 메일과 연결됨. 여기서 올리면 두 통이 됨
                _store.ClearSentUpload(item.Id);
                continue;
            }
            try
            {
                var uid = await FindByMessageIdAsync(sent, item.MessageId, ct);
                if (uid == null)
                {
                    uid = await sent.AppendAsync(new AppendRequest(_store.LoadMessage(item), MessageFlags.Seen, item.Date), ct);
                    uploaded++;
                }
                _store.UpdateServerLocation(item.Id, sent.FullName, uid?.Id ?? 0, sent.UidValidity);
                _store.ClearSentUpload(item.Id);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (client.IsConnected)
            {
                error = ex.Message;
                bool gaveUp = _store.FailSentUpload(item.Id, MaxAttempts);
                Log.Write($"Sent upload {(gaveUp ? "gave up" : "failed")} [{account.EmailAddress}] '{item.MessageId}': {ex.Message}");
            }
        }
        return (uploaded, error);
    }

    /// <summary>SMTP 로 보낸 메일을 항상 스스로 보낸 편지함에 저장하는 서비스 (Gmail, Outlook.com / Microsoft 365)</summary>
    private static bool ServerSavesSentMail(MailAccount account, ImapClient client) =>
        client.Capabilities.Contains(ImapCapability.GMailExt1)
        || account.AuthMethod == AuthMethod.OAuthMicrosoft
        || account.IncomingHost.EndsWith("office365.com", StringComparison.OrdinalIgnoreCase)
        || account.IncomingHost.EndsWith("outlook.com", StringComparison.OrdinalIgnoreCase);
}
