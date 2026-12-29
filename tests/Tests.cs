using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

// Standalone synthetic app. No interaction with the vendor client or network.
internal static class Tests
{
    static int count;
    static string file;
    static void Check(bool ok,string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        count++;
    }
    static void Reject(Action action,string label)
    {
        bool rejected = false;
        try { action(); } catch { rejected = true; }
        Check(rejected,label);
    }
    sealed class TestWindow : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }
    static void Dialog(string test,string expected)
    {
        var ready = new ManualResetEvent(false);
        var form = (Form)null;
        int clicks=0, reservations=0;
        string typed = null;
        var ui = new Thread(delegate() {
            form = new TestWindow { Text="解密申请", Size=new Size(510,268), ShowInTaskbar=false };
            var list = new ListView { View=View.Details, Width=451,Height=64,Top=10,Left=10 };
            list.Columns.Add("路径",437);
            list.Items.Add(test == "other" ? file + ".other" : file);
            if (test == "extra") list.Items.Add("other.cpp");
            var route = new CheckBox { Text="研发审批流程", Checked=test!="no-route", Left=10,Top=83, Width=220 };
            var memo = new TextBox { AccessibleName="申请原因", Multiline=true, Left=10,Top=112,Width=450,Height=50 };
            if (test=="existing") memo.Text="已有说明";
            var send = new Button { Text=test == "wrong-action" ? "直接解密" : "发送申请", Left=335,Top=175,Width=120, Height=36,Enabled=test!="disabled" };
            form.Controls.AddRange(new Control[]{list,route,memo,send});
            if (test == "routes") form.Controls.Add(new CheckBox { Text="其他审批流程", Checked=true, Left=240,Top=83, Width=180 });
            send.Click += delegate {
                clicks++;
                typed=memo.Text;
                if (test == "send") {
                    var feedback = new TestWindow { Text="测试回执", Size=new Size(200,100), ShowInTaskbar=false };
                    feedback.Controls.Add(new Label { Text="申请提交成功", AutoSize=true });
                    feedback.Show(form);
                }
            };
            form.Shown += delegate { ready.Set(); };
            Application.Run(form);
        });
        ui.IsBackground=true;
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        try {
            if (!ready.WaitOne(5000)) throw new Exception("test form unavailable");
            var model=ApplicationForm.Wait(Process.GetCurrentProcess().Id,file,2500);
            if (model == null) throw new Exception("test form not detected");
            string actual=model.ProcessForm(test!="draft",()=>test!="changed",()=>{reservations++;return test!="duplicate";});
            Check(expected==actual,test+" expected="+expected+" actual="+actual+" clicks="+clicks);
            if (test=="send" || test=="no-receipt") Check(clicks==1 && reservations==1 && typed==ApplicationForm.Reason,"one exact request");
            else Check(clicks==0,"no submission");
        } finally {
            if (form != null && form.IsHandleCreated) form.BeginInvoke(new Action(form.Close));
            ui.Join(2500);
            ready.Close();
        }
    }

    static void Updates(string dir,string channel,string exe)
    {
        var text=File.ReadAllText(channel);
        var release=new Release(text);
        var bytes=File.ReadAllBytes(exe);
        var starting = new Version("0.0.0");
        Reject(()=>new Release(text.Replace(release.Number.ToString(),"99.0.0")),"modified version");
        Reject(()=>new Release(text.Replace(release.Hash,new string('a',64))),"modified digest");
        var changed=(byte[])bytes.Clone();
        changed[10] ^= 1;
        Reject(()=>release.Activate(dir,changed,starting),"tampered download");
        Check(!File.Exists(Path.Combine(dir,"current.txt")),"no activation on bad download");
        release.Activate(dir,bytes,starting);
        using (release.VerifiedBinary(dir)) { Check(File.Exists(Path.Combine(dir,"current.txt")),"signed upgrade"); }
        Reject(()=>release.Activate(dir,bytes,release.Number),"same version");
        Reject(()=>release.Activate(dir,bytes,new Version("60000.0.0")),"rollback");
        File.WriteAllBytes(release.Binary(dir),changed);
        Reject(()=>release.VerifiedBinary(dir),"corrupt cache");
    }

    [MTAThread] public static int Main(string[] args)
    {
        string dir = Path.Combine(Path.GetTempPath(),"ld-check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try {
            if (args.Length==2) Updates(dir,args[0],args[1]);
            else {
                file=Path.Combine(dir,"开发 1.c");
                File.WriteAllText(file,"// synthetic");
                Check(Program.LocalFile(file)==file,"literal local path");
                Check(Program.LocalFile(dir)==null && Program.LocalFile(file+":stream")==null &&
                    Program.LocalFile(@"\\example\share\file")==null && Program.LocalFile("*.c")==null,"invalid targets");
                Check(GreenShield.IsApplyLabel("申请解密(&D)") && GreenShield.IsApplyLabel("申请解密文件") &&
                    !GreenShield.IsApplyLabel("批量解密") && !GreenShield.IsApplyLabel("申请直接外发") &&
                    !GreenShield.IsApplyLabel("直接解密"),"menu action filter");
                var t = new Ticket(file,dir);
                Check(!t.Pending() && t.Reserve() && !new Ticket(file,dir).Reserve(),"deduplication across invocations");
                File.AppendAllText(file,"changed");
                Check(!t.Unchanged() && new Ticket(file,dir).Pending(),"changed file and cooldown");
                Dialog("send","submitted");
                Dialog("draft","prepared");
                Dialog("extra","file_list_unverified");
                Dialog("other","file_list_unverified");
                Dialog("no-route","workflow_unverified");
                Dialog("routes","workflow_unverified");
                Dialog("disabled","button_unavailable");
                Dialog("wrong-action","button_unverified");
                Dialog("existing","reason_already_set");
                Dialog("changed","file_changed");
                Dialog("duplicate","duplicate");
                Dialog("no-receipt","receipt_unknown");
            }
            Console.WriteLine("{0} passed.",count);
            return 0;
        } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally {
            // Only artifacts the test created in its fresh private temp folder.
            foreach (var path in Directory.GetFiles(dir)) File.Delete(path);
            foreach (var sub in Directory.GetDirectories(dir)) {
                if (File.Exists(Path.Combine(sub,"LdRequest.exe"))) File.Delete(Path.Combine(sub,"LdRequest.exe"));
                Directory.Delete(sub);
            }
            Directory.Delete(dir);
        }
    }
}
