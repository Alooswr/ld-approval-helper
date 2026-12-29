using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class Ticket
{
    readonly string path, marker;
    readonly long length, writeTime;
    internal Ticket(string file, string dir)
    {
        path=file;
        var info = new FileInfo(path);
        length=info.Length;
        writeTime=info.LastWriteTimeUtc.Ticks;
        string id = Release.Digest(new MemoryStream(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        marker=Path.Combine(dir,id + ".pending");
    }
    internal bool Unchanged()
    {
        var now = new FileInfo(path);
        return now.Exists && now.Length == length && now.LastWriteTimeUtc.Ticks == writeTime && Program.LocalFile(path) == path;
    }
    string Stamp { get { return length + ":" + writeTime; } }
    internal bool Pending()
    {
        return File.Exists(marker) && (File.GetLastWriteTimeUtc(marker) > DateTime.UtcNow.AddHours(-24) ||
            File.ReadAllText(marker) == Stamp);
    }
    internal bool Reserve()
    {
        if (Pending()) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(marker));
        // Serialize before invoking the client. If it times out, do not send again.
        File.WriteAllText(marker,Stamp);
        return true;
    }
}

internal static class Program
{
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LdApprovalHelper");
    static readonly string Cache = Path.Combine(Home,"updates");
    static readonly string Enable = Path.Combine(Home,"auto.enabled");
    static string updater = "offline";

    internal static string LocalFile(string input)
    {
        if (String.IsNullOrWhiteSpace(input) || !Regex.IsMatch(input,@"^[A-Za-z]:[\\/]") ||
            input.Substring(2).IndexOfAny(new[]{':','*','?','"','|','<','>'}) >= 0 ||
            input.Any(Char.IsControl) || input.EndsWith(" ") || input.EndsWith(".")) return null;
        string path = Path.GetFullPath(input);
        if (new DriveInfo(Path.GetPathRoot(path)).DriveType != DriveType.Fixed || !File.Exists(path)) return null;
        var info = new FileInfo(path);
        if ((info.Attributes & (FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Offline)) != 0 ||
            new[]{".lnk",".url",".pif",".scf",".website",".search-ms",".library-ms"}.Contains(info.Extension,StringComparer.OrdinalIgnoreCase)) return null;
        for (var p=info.Directory;p!=null;p=p.Parent)
            if ((p.Attributes & FileAttributes.ReparsePoint)!=0) return null;
        return path;
    }

    static int Result(string code, object data = null)
    {
        var output = new { status=code, version=Release.Current.ToString(), update=updater, details=data };
        Console.WriteLine(new JavaScriptSerializer().Serialize(output));
        switch (code) {
            case "ready": case "no_lock": case "encrypted": case "prepared": case "submitted":
            case "current": case "updated": case "duplicate": case "auto_disabled": return 0;
            case "receipt_unknown": return 3;
            default: return 2;
        }
    }

    static int Handle(string action, string file)
    {
        var ld = new GreenShield();
        bool enabled = File.Exists(Enable);
        if (action == "doctor") return Result(ld.Ready ? "ready":"client_unavailable",
            new { overlayHandlers=ld.Count, menuRegistered=ld.Menu, approvalRunning=ld.ClientId>0, autoEnabled=enabled });
        if (ld.Count == 0) return Result("detector_unavailable");
        var ticket = new Ticket(file,Path.Combine(Home,"requests"));
        if (!ld.HasLock(file)) return Result("no_lock");
        if (action == "check") return Result("encrypted");
        if (action == "auto" && !enabled) return Result("auto_disabled");
        if (!ld.Ready) return Result("client_unavailable");
        if (ticket.Pending()) return Result("duplicate");
        if (ApplicationForm.Busy(ld.ClientId)) return Result("existing_dialog");
        if (!ticket.Unchanged()) return Result("file_changed");
        if (!ld.OpenApplication(file)) return Result("menu_unavailable");
        var form = ApplicationForm.Wait(ld.ClientId,file,6000);
        if (form == null) return Result("form_unavailable");
        return Result(form.ProcessForm(action != "prepare",
            () => ticket.Unchanged() && ld.HasLock(file) && (action != "auto" || File.Exists(Enable)),ticket.Reserve));
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try {
            bool offline = args.Length>0 && args.Last() == "--offline";
            if (offline) args = args.Take(args.Length-1).ToArray();
            string action = args.Length == 0 ? "doctor" : args[0].ToLowerInvariant();
            bool fileMode = new[]{"check","prepare","request","auto"}.Contains(action);
            if ((!fileMode && action != "doctor" && action != "update") ||
                (fileMode ? args.Length != 2 : args.Length > 1) || (action == "update" && offline)) return Result("invalid_arguments");
            string file = fileMode ? LocalFile(args[1]) : null;
            if (fileMode && file == null) return Result("invalid_file");
            Release active;
            using (var gate = new Mutex(false,@"Local\LdApprovalHelper.Release")) {
                try { if (!gate.WaitOne(2000)) return Result("busy"); } catch (AbandonedMutexException) { }
                try { active = Release.Resolve(Cache, action == "update",offline,out updater); }
                finally { gate.ReleaseMutex(); }
            }
            if (action == "update") return Result(updater,new { effectiveVersion=(active == null ? Release.Current : active.Number).ToString() });
            if (active != null) return active.Run(Cache,action,file);
            using (var gate = new Mutex(false,@"Local\LdApprovalHelper.Form")) {
                try { if (!gate.WaitOne(0)) return Result("busy"); } catch (AbandonedMutexException) { }
                try { return Handle(action,file); }
                finally { gate.ReleaseMutex(); }
            }
        } catch (Exception ex) {
            return Result("stopped",new { error=ex.GetType().Name, hresult=ex.HResult.ToString("X8") });
        }
    }
}
