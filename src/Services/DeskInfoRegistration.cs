using System.Diagnostics;

namespace MailClient.Services;

/// <summary>
/// 시작 메뉴에 DeskInfo 가 등록돼 있으면 실행 중인 이 프로세스를 DeskInfo 에 알립니다.
/// 시작할 때 "DeskInfo.exe --add-program Mail [pid]", 끝날 때 "DeskInfo.exe --del-program [pid]".
/// </summary>
public static class DeskInfoRegistration
{
    private const string DeskInfoName = "DeskInfo";
    private const string ProgramName = "Mail";

    private static readonly object Gate = new();
    private static string? _exe;      // 등록에 쓴 DeskInfo.exe (등록했을 때만)
    private static bool _closed;      // 종료 처리가 끝났으면 늦게 끝난 등록을 무시

    /// <summary>백그라운드에서 등록 (시작 메뉴 검색이 시작을 늦추지 않도록)</summary>
    public static void RegisterInBackground() => Task.Run(Register);

    private static void Register()
    {
        try
        {
            if (FindDeskInfo() is not { } exe) return;
            lock (Gate)
            {
                if (_closed) return;
                if (!Run(exe, "--add-program", ProgramName, Environment.ProcessId.ToString())) return;
                _exe = exe;
            }
            Log.Write($"DeskInfo: --add-program {ProgramName} {Environment.ProcessId}");
        }
        catch (Exception ex)
        {
            Log.Error("DeskInfo register", ex);
        }
    }

    /// <summary>등록했으면 해제. 프로그램이 끝날 때 한 번 호출</summary>
    public static void Unregister()
    {
        try
        {
            string? exe;
            lock (Gate)
            {
                _closed = true;
                exe = _exe;
                _exe = null;
            }
            if (exe != null && Run(exe, "--del-program", Environment.ProcessId.ToString()))
                Log.Write($"DeskInfo: --del-program {Environment.ProcessId}");
        }
        catch (Exception ex)
        {
            Log.Error("DeskInfo unregister", ex);
        }
    }

    /// <summary>시작 메뉴 바로 가기의 대상 exe, 없으면 PATH 의 DeskInfo.exe. 시작 메뉴에 없으면 null</summary>
    private static string? FindDeskInfo()
    {
        if (FolderOpener.FindStartMenuShortcut(DeskInfoName) is not { } shortcut) return null;
        if (FolderOpener.ShortcutTarget(shortcut) is { } target
            && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            return target;
        return FolderOpener.FindOnPath(DeskInfoName) is { } onPath
               && onPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? onPath : null;
    }

    private static bool Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        return p != null;
    }
}
