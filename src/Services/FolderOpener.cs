using System.Diagnostics;

namespace MailClient.Services;

/// <summary>
/// 폴더 열기. 시작 메뉴에 TinyExplorer 가 등록돼 있으면 "texp [경로]" 로, 아니면 Windows 탐색기로 엽니다.
/// </summary>
public static class FolderOpener
{
    private const string TinyExplorerName = "TinyExplorer";

    /// <summary>폴더를 엽니다 (없으면 만듦). 실행하지 못하면 예외</summary>
    public static void Open(string folder)
    {
        Directory.CreateDirectory(folder);
        if (FindTinyExplorerShortcut() is { } shortcut)
        {
            try
            {
                if (StartTexp(folder, shortcut)) return;
            }
            catch (Exception ex)
            {
                Log.Error("open folder with TinyExplorer", ex);   // 탐색기로 대신 엶
            }
        }
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });
    }

    /// <summary>
    /// "texp [경로]" 실행. texp 가 PATH 에 있으면 그것을(.bat/.cmd 는 콘솔 창 없이),
    /// 없으면 시작 메뉴 바로 가기의 TinyExplorer.exe 를 texp 와 같은 인수(--add [경로])로 실행합니다.
    /// </summary>
    private static bool StartTexp(string folder, string shortcut)
    {
        if (FindOnPath("texp") is { } texp)
        {
            var ext = Path.GetExtension(texp);
            if (ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) || ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                // cmd /c ""texp.bat" "경로"" : 바깥 따옴표는 cmd 가 벗겨냄
                Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
                {
                    Arguments = $"/d /c \"\"{texp}\" \"{folder}\"\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo(texp) { ArgumentList = { folder }, UseShellExecute = false });
            }
            return true;
        }

        if (ShortcutTarget(shortcut) is { } exe && File.Exists(exe))
        {
            Process.Start(new ProcessStartInfo(exe) { ArgumentList = { "--add", folder }, UseShellExecute = false });
            return true;
        }
        return false;
    }

    /// <summary>시작 메뉴(사용자, 모든 사용자)에서 TinyExplorer 바로 가기(.lnk) 찾기</summary>
    internal static string? FindTinyExplorerShortcut()
    {
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu)
                 })
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            try
            {
                var found = Directory.EnumerateFiles(root, TinyExplorerName + ".lnk",
                        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive })
                    .FirstOrDefault();
                if (found != null) return found;
            }
            catch (Exception ex)
            {
                Log.Error("find TinyExplorer shortcut", ex);
            }
        }
        return null;
    }

    /// <summary>PATH 에서 실행 파일 찾기 (PATHEXT 확장자: .exe, .bat, .cmd 등)</summary>
    private static string? FindOnPath(string name)
    {
        var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var dir in dirs)
        {
            foreach (var ext in exts)
            {
                try
                {
                    var path = Path.Combine(Environment.ExpandEnvironmentVariables(dir.Trim('"')), name + ext);
                    if (File.Exists(path)) return path;
                }
                catch (ArgumentException) { }   // 잘못된 PATH 항목
            }
        }
        return null;
    }

    /// <summary>바로 가기(.lnk)의 대상 경로</summary>
    private static string? ShortcutTarget(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(lnk);
            return (string?)link.TargetPath;
        }
        catch (Exception ex)
        {
            Log.Error("read shortcut", ex);
            return null;
        }
    }
}
