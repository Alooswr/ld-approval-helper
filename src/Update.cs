using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class Release
{
    internal static readonly Version Current = new Version(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
    const string Origin = "https://github.com/Alooswr/ld-approval-helper/releases/";
    internal readonly Version Number;
    internal readonly string Hash;
    internal readonly string Manifest;
    internal string Tag { get { return "v" + Number; } }

    // The signature binds the project, version and exact executable together.
    internal Release(string text)
    {
        if (text.Length > 1024) throw new InvalidDataException("channel_size");
        string[] lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        if (lines.Length != 4 || lines[0] != "ld-approval-helper" ||
            !Regex.IsMatch(lines[1], @"^[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}$") ||
            !Regex.IsMatch(lines[2], "^[a-f0-9]{64}$")) throw new InvalidDataException("channel_format");
        Number = new Version(lines[1]);
        Hash = lines[2];
        Manifest = text;
        byte[] data = Encoding.ASCII.GetBytes(String.Join("\n", lines, 0, 3));
        using (var key = CngKey.Import(Convert.FromBase64String(ReleaseKey.Public), CngKeyBlobFormat.EccPublicBlob))
        using (var verifier = new ECDsaCng(key)) {
            verifier.HashAlgorithm = CngAlgorithm.Sha256;
            if (!verifier.VerifyData(data, Convert.FromBase64String(lines[3])))
                throw new CryptographicException("bad_signature");
        }
    }

    static byte[] Download(string route, int limit)
    {
        var req = (HttpWebRequest)WebRequest.Create(Origin + route);
        req.UserAgent = "ld-approval-helper";
        req.Timeout = 7500;
        req.ReadWriteTimeout = 7500;
        req.AllowAutoRedirect = true;
        req.MaximumAutomaticRedirections = 5;
        req.UseDefaultCredentials = false;
        using (var response = (HttpWebResponse)req.GetResponse()) {
            var url = response.ResponseUri;
            if (url.Scheme != "https" || !(url.Host == "github.com" ||
                url.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("unexpected_origin");
            if (response.ContentLength > limit) throw new InvalidDataException("size");
            using (var stream = response.GetResponseStream())
            using (var mem = new MemoryStream()) {
                byte[] part = new byte[8192];
                int n;
                while ((n = stream.Read(part,0,part.Length)) != 0) {
                    if (mem.Length + n > limit) throw new InvalidDataException("size");
                    mem.Write(part,0,n);
                }
                return mem.ToArray();
            }
        }
    }

    internal static string Digest(Stream stream)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }

    internal string Binary(string root) { return Path.Combine(root,Tag,"LdRequest.exe"); }
    internal FileStream VerifiedBinary(string root)
    {
        string file = Binary(root);
        var stream = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        try {
            if (Digest(stream) != Hash || FileVersionInfo.GetVersionInfo(file).FileVersion != Number + ".0")
                throw new InvalidDataException("bad_binary");
            return stream;
        } catch { stream.Dispose(); throw; }
    }

    // Publish the pointer last. A failed download or validation leaves the old one intact.
    internal void Activate(string root, byte[] body, Version floor)
    {
        if (Number <= floor) throw new InvalidDataException("not_newer");
        string bin = Binary(root);
        string dir = Path.GetDirectoryName(bin);
        Directory.CreateDirectory(dir);
        string stage = Path.Combine(dir,Guid.NewGuid().ToString("N") + ".tmp");
        string channel = Path.Combine(root,"current.txt");
        string next = stage + ".channel";
        try {
            if (Digest(new MemoryStream(body)) != Hash) throw new InvalidDataException("bad_digest");
            File.WriteAllBytes(stage,body);
            if (File.Exists(bin)) File.Replace(stage,bin,null);
            else File.Move(stage,bin);
            using (VerifiedBinary(root)) {
                File.WriteAllText(next,Manifest,Encoding.ASCII);
                if (File.Exists(channel)) File.Replace(next,channel,null);
                else File.Move(next,channel);
            }
        } finally {
            if (File.Exists(stage)) File.Delete(stage);
            if (File.Exists(next)) File.Delete(next);
        }
    }

    internal static Release Resolve(string root, bool force, bool offline, out string state)
    {
        state = offline ? "offline" : "cached";
        Release active = null;
        Version floor = Current;
        try {
            Directory.CreateDirectory(root);
            string path = Path.Combine(root,"current.txt");
            if (File.Exists(path)) {
                try {
                    var found = new Release(File.ReadAllText(path));
                    if (found.Number > Current) {
                        using (found.VerifiedBinary(root)) { active = found; floor = found.Number; }
                    }
                } catch { state = "invalid_cache"; }
            }
            string stamp = Path.Combine(root,"last-check");
            if (!offline && (force || state == "invalid_cache" ||
                File.GetLastWriteTimeUtc(stamp) < DateTime.UtcNow.AddMinutes(-15))) {
                try {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    var remote = new Release(Encoding.ASCII.GetString(Download("latest/download/channel.txt",1024)));
                    if (remote.Number > floor) {
                        remote.Activate(root,Download("download/" + remote.Tag + "/LdRequest.exe", 4194304),floor);
                        active = remote;
                        state = "updated";
                    } else if (remote.Number < floor) state = "older_ignored";
                    else state = "current";
                } finally { File.WriteAllText(stamp,DateTime.UtcNow.ToString("o")); }
            }
        } catch (WebException) { state = "unreachable"; }
          catch (Exception) { state = "update_rejected"; }
        return active;
    }

    // No shell, no forwarding arbitrary switches. Hold the validated file open until startup.
    internal int Run(string root, string action, string file)
    {
        var psi = new ProcessStartInfo(Binary(root), action + (file == null ? "" : " \"" + file + "\"") + " --offline");
        psi.UseShellExecute = false;
        psi.WorkingDirectory = Path.GetDirectoryName(psi.FileName);
        Process child;
        using (VerifiedBinary(root)) { child = Process.Start(psi); }
        using (child) { child.WaitForExit(); return child.ExitCode; }
    }
}
