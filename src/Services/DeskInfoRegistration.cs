using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace MailClient.Services;

/// <summary>
/// 실행 중인 이 프로세스를 DeskInfo 의 "Programs" 목록에 올리고 내립니다.
/// DeskInfo 창 핸들은 DeskInfo 가 보내는 "sysnet.DeskInfo.SetCurrentTheme" 메시지의 lParam 으로 알게 되며,
/// 그 창에 WM_COPYDATA 를 보냅니다 (dwData: CMD_ADD_PROGRAM / CMD_DEL_PROGRAM, lpData: UTF-8 JSON).
/// </summary>
public static class DeskInfoRegistration
{
    private const string ProgramName = "Mail";

    // DeskInfo (MainForm.CopyData.cs) 가 정의한 명령
    private const int CMD_ADD_PROGRAM = 1;
    private const int CMD_DEL_PROGRAM = 2;

    private const int WM_COPYDATA = 0x004A;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint TimeoutMs = 3000;

    /// <summary>마지막으로 SetCurrentTheme 의 lParam 으로 받은 DeskInfo 창 핸들</summary>
    public static IntPtr DeskInfoWindow { get; private set; }

    private static bool _registered;   // 지금 DeskInfoWindow 에 등록돼 있는지

    /// <summary>
    /// SetCurrentTheme 을 받았을 때 (UI 스레드). 창 핸들을 보관하고, 아직 그 창에 등록하지 않았으면
    /// CMD_ADD_PROGRAM 을 보냅니다. DeskInfo 가 다시 시작돼 창 핸들이 바뀌면 새 창에 다시 등록합니다.
    /// </summary>
    public static void OnDeskInfoWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;   // 이전 버전 DeskInfo 는 lParam 을 보내지 않음
        if (hwnd == DeskInfoWindow && _registered) return;
        DeskInfoWindow = hwnd;
        try
        {
            _registered = Send(hwnd, CMD_ADD_PROGRAM, new { name = ProgramName, pid = Environment.ProcessId });
            Log.Write($"DeskInfo: CMD_ADD_PROGRAM {ProgramName} {Environment.ProcessId} -> {(_registered ? "ok" : "refused")}");
        }
        catch (Exception ex)
        {
            _registered = false;
            Log.Error("DeskInfo register", ex);
        }
    }

    /// <summary>등록돼 있으면 CMD_DEL_PROGRAM 을 보내 해제. 프로그램이 끝날 때 한 번 호출</summary>
    public static void Unregister()
    {
        if (!_registered) return;
        _registered = false;
        try
        {
            if (!IsWindow(DeskInfoWindow)) return;   // DeskInfo 가 이미 끝남
            bool ok = Send(DeskInfoWindow, CMD_DEL_PROGRAM, new { pid = Environment.ProcessId });
            Log.Write($"DeskInfo: CMD_DEL_PROGRAM {Environment.ProcessId} -> {(ok ? "ok" : "refused")}");
        }
        catch (Exception ex)
        {
            Log.Error("DeskInfo unregister", ex);
        }
    }

    /// <summary>WM_COPYDATA 전송. DeskInfo 가 명령을 처리했으면 (반환값 1) true</summary>
    private static bool Send(IntPtr hwnd, int command, object payload)
    {
        if (!IsWindow(hwnd)) return false;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var buffer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, buffer, bytes.Length);
            var data = new COPYDATASTRUCT { dwData = command, cbData = bytes.Length, lpData = buffer };
            // 응답하지 않는 DeskInfo 때문에 멈추지 않도록 시간 제한
            var sent = SendMessageTimeout(hwnd, WM_COPYDATA, IntPtr.Zero, ref data, SMTO_ABORTIFHUNG, TimeoutMs, out var result);
            return sent != IntPtr.Zero && result == 1;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr wParam, ref COPYDATASTRUCT lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);
}
