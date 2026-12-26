using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DualSenseTool.Core;

/// <summary>Nombre del proceso de la ventana que esta en primer plano (el juego que se esta jugando).</summary>
public static class ForegroundApp
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder path, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private const uint QueryLimitedInformation = 0x1000;

    /// <summary>
    /// true si la ventana de adelante es un juego de Xbox / Game Pass. Alcanza con el permiso
    /// minimo de consulta, asi funciona aunque el ejecutable este protegido.
    /// </summary>
    public static bool IsXboxGame()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        if (pid == 0) return false;
        var handle = OpenProcess(QueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return false;
        try
        {
            var path = new System.Text.StringBuilder(1024);
            uint size = (uint)path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref size) && IsXboxGamePath(path.ToString());
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Todo juego publicado para Xbox en PC trae MicrosoftGame.config en la raiz del paquete;
    /// las apps comunes de la Microsoft Store no. Se busca desde el ejecutable hacia arriba.
    /// </summary>
    internal static bool IsXboxGamePath(string executablePath)
    {
        var dir = Path.GetDirectoryName(executablePath);
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "MicrosoftGame.config"))) return true;
            dir = Path.GetDirectoryName(dir);
        }
        return false;
    }

    public static string? GetProcessName()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // el proceso termino entre las dos llamadas
        }
    }
}
