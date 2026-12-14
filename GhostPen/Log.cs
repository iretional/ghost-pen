using System.Text;
using System;

namespace GhostPen;

/// <summary>Appends lines to ghost-pen.log in <see cref="Os.DataDir"/> (next to the exe on Windows).</summary>
static class Log
{
    public static readonly string PathName = System.IO.Path.Combine(Os.DataDir, "ghost-pen.log");
    static readonly object Gate = new();
    public static void Reset() { try { System.IO.File.WriteAllText(PathName, ""); } catch { } }
    public static void Write(string msg)
    {
        try { lock (Gate) System.IO.File.AppendAllText(PathName, $"{DateTime.Now:HH:mm:ss.fff} {msg}\r\n", Encoding.UTF8); }
        catch { }
    }
}
