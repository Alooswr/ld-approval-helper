using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

internal sealed class ApplicationForm
{
    internal const string Reason = "嵌入式研发编译、联调和测试，由 AI 发起";
    readonly int pid;
    readonly AutomationElement window;
    readonly string file;

    static bool Named(string s, params string[] names)
    {
        return names.Contains((s ?? "").Replace("&","").Trim());
    }

    static AutomationElement[] Windows(int processId)
    {
        var roots = AutomationElement.RootElement.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ProcessIdProperty,processId)).Cast<AutomationElement>().ToArray();
        var dialogs = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Window),
            new PropertyCondition(AutomationElement.ProcessIdProperty,processId));
        return roots.Concat(roots.SelectMany(r=>r.FindAll(TreeScope.Descendants,dialogs)
            .Cast<AutomationElement>())).Where(w => !w.Current.IsOffscreen).ToArray();
    }

    static bool IsDialog(AutomationElement w)
    {
        return Named(w.Current.Name,"文件解密申请","解密申请","申请解密文件","申请解密");
    }

    static T Pattern<T>(AutomationElement item, AutomationPattern pattern) where T : class
    {
        object value;
        return item.TryGetCurrentPattern(pattern,out value) ? value as T : null;
    }

    static AutomationElement[] Fields(AutomationElement root)
    {
        return root.FindAll(TreeScope.Descendants,Condition.TrueCondition)
            .Cast<AutomationElement>().ToArray();
    }

    static bool Visible(AutomationElement el) { return el.Current.IsEnabled && !el.Current.IsOffscreen; }

    internal static bool Busy(int pid) { return Windows(pid).Any(IsDialog); }
    internal static ApplicationForm Wait(int pid,string path,int milliseconds)
    {
        var time = Stopwatch.StartNew();
        do {
            var forms = Windows(pid).Where(IsDialog).ToArray();
            if (forms.Length > 1) return null;
            if (forms.Length == 1 && Visible(forms[0])) return new ApplicationForm(pid,forms[0],path);
            Thread.Sleep(125);
        } while (time.ElapsedMilliseconds < milliseconds);
        return null;
    }

    ApplicationForm(int process,AutomationElement form,string path)
    {
        pid = process;
        window = form;
        file = path;
    }

    static bool IsRow(AutomationElement item)
    {
        ControlType t = item.Current.ControlType;
        return t == ControlType.ListItem || t == ControlType.DataItem;
    }

    static IEnumerable<string> RowValues(AutomationElement row)
    {
        foreach (var item in new[]{ row }.Concat(Fields(row))) {
            yield return item.Current.Name;
            var p = Pattern<ValuePattern>(item,ValuePattern.Pattern);
            if (p != null) yield return p.Current.Value;
        }
    }

    bool OneExactFile(AutomationElement[] fields)
    {
        var containers = fields.Where(x => x.Current.ControlType == ControlType.List ||
            x.Current.ControlType == ControlType.Table || x.Current.ControlType == ControlType.DataGrid);
        int matches = 0;
        foreach (var list in containers) {
            var rows = Fields(list).Where(IsRow).ToArray();
            if (!rows.Any(x => RowValues(x).Any(s => String.Equals(s,file,StringComparison.OrdinalIgnoreCase)))) continue;
            if (rows.Length != 1 || list.Current.IsOffscreen) return false;
            var grid = Pattern<GridPattern>(list,GridPattern.Pattern);
            if (grid != null && grid.Current.RowCount != 1) return false;
            matches++;
        }
        return matches == 1;
    }

    static bool IsRoute(AutomationElement item)
    {
        var t = item.Current.ControlType;
        if (t != ControlType.CheckBox && t != ControlType.RadioButton && t != ControlType.TreeItem && !IsRow(item)) return false;
        string label = item.Current.Name;
        if (String.IsNullOrWhiteSpace(label) || label.Contains(@"\") || item.Current.IsOffscreen) return false;
        // Unrelated options on this dialog must never be interpreted as an approval route.
        if (new[]{"覆盖","压缩","下载","通知","加密","打包","目录","永久","记住","删除","全选","自动解密","免审","跳过","外发","验证码","离线"}.Any(label.Contains)) return false;
        bool routeGroup = false;
        var p = TreeWalker.ControlViewWalker.GetParent(item);
        while (p != null && p.Current.ControlType != ControlType.Window) {
            if ((p.Current.Name ?? "").Contains("流程")) { routeGroup=true; break; }
            p = TreeWalker.ControlViewWalker.GetParent(p);
        }
        if (!routeGroup && !label.Contains("流程") && !label.Contains("审批")) return false;
        var toggle = Pattern<TogglePattern>(item,TogglePattern.Pattern);
        if (toggle != null) return toggle.Current.ToggleState == ToggleState.On;
        var selected = Pattern<SelectionItemPattern>(item,SelectionItemPattern.Pattern);
        return selected != null && selected.Current.IsSelected;
    }

    static bool IsMemo(AutomationElement el)
    {
        if (el.Current.ControlType != ControlType.Edit && el.Current.ControlType != ControlType.Document) return false;
        if (el.Current.IsPassword || !Visible(el)) return false;
        string name = el.Current.Name ?? "";
        return name.Contains("原因") || name.Contains("理由") || name.Contains("事由") ||
            Named(el.Current.ClassName,"TMemo","TRichEdit","TcxCustomInnerMemo","TcxCustomMemo") ||
            (el.Current.ClassName == "Edit" && el.Current.BoundingRectangle.Height >= 42);
    }

    // Multiline native edit controls sometimes expose TextPattern but no ValuePattern.
    sealed class Memo
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="SendMessageTimeoutW")]
        static extern IntPtr TextMessage(IntPtr window, int message, IntPtr count, [In,Out] StringBuilder text,
            uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int process);
        readonly AutomationElement el;
        readonly ValuePattern api;
        internal Memo(AutomationElement control)
        {
            el=control;
            api=Pattern<ValuePattern>(el,ValuePattern.Pattern);
        }
        internal bool CanWrite { get {
            return api != null ? !api.Current.IsReadOnly :
                el.Current.NativeWindowHandle != 0 && (Named(el.Current.ClassName,"Edit","TMemo","TRichEdit") ||
                    el.Current.ClassName.StartsWith("WindowsForms10.EDIT.",StringComparison.Ordinal));
        } }
        string Native(string value)
        {
            var handle = new IntPtr(el.Current.NativeWindowHandle);
            int owner;
            GetWindowThreadProcessId(handle,out owner);
            if (owner != el.Current.ProcessId || !Visible(el)) throw new InvalidOperationException();
            var buffer = new StringBuilder(value ?? "",2048);
            IntPtr result;
            if (TextMessage(handle,value == null ? 13 : 12,new IntPtr(value == null ? buffer.Capacity : 0),
                buffer,2,1500,out result) == IntPtr.Zero || (value != null && result == IntPtr.Zero))
                throw new InvalidOperationException();
            return buffer.ToString();
        }
        internal string Value { get { return api == null ? Native(null) : api.Current.Value; } }
        internal void SetValue(string s) { if (api == null) Native(s); else api.SetValue(s); }
    }

    // Bind only to one already-selected approval workflow. Never choose an approver.
    string Validate(out Memo reason,out InvokePattern send,out string route)
    {
        reason=null; send=null; route=null;
        if (!Visible(window) || !IsDialog(window) || window.Current.ProcessId != pid) return "dialog_changed";
        var fields = Fields(window);
        if (!OneExactFile(fields)) return "file_list_unverified";
        var selected = fields.Where(IsRoute).ToArray();
        if (selected.Length != 1) return "workflow_unverified";
        route = selected[0].Current.Name;
        var edits = fields.Where(IsMemo).ToArray();
        if (edits.Length != 1) return "reason_unverified";
        reason = new Memo(edits[0]);
        if (!reason.CanWrite) return "reason_readonly";
        var buttons = fields.Where(x => x.Current.ControlType == ControlType.Button &&
            Named(x.Current.Name,"发送申请","提交申请")).ToArray();
        if (buttons.Length != 1) return "button_unverified";
        if (Visible(buttons[0])) send = Pattern<InvokePattern>(buttons[0],InvokePattern.Pattern);
        return null;
    }

    internal string ProcessForm(bool submit, Func<bool> stillMatches, Func<bool> reserve)
    {
        Memo reason;
        InvokePattern send;
        string route;
        var error = Validate(out reason,out send,out route);
        if (error != null) return error;
        var value = reason.Value.Trim();
        if (value.Length > 0 && value != Reason) return "reason_already_set";
        if (value.Length == 0) reason.SetValue(Reason);
        Thread.Sleep(180);
        string after;
        error = Validate(out reason,out send,out after);
        if (error != null) return error;
        if (route != after || reason.Value.Trim() != Reason) return "dialog_changed";
        if (send == null) return "button_unavailable";
        if (!submit) return "prepared";
        // No generic Enter, coordinates, confirmation dialogs or blind retries.
        var before = new HashSet<int>(Windows(pid).Select(x=>x.Current.NativeWindowHandle));
        if (!stillMatches()) return "file_changed";
        if (!reserve()) return "duplicate";
        try {
            send.Invoke();
            var timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 4000) {
                Thread.Sleep(160);
                foreach (var w in Windows(pid)) {
                    if (before.Contains(w.Current.NativeWindowHandle)) continue;
                    var messages = Fields(w).Where(x => x.Current.ControlType == ControlType.Text).Select(x=>x.Current.Name);
                    if (messages.Any(s=>Named(s,"申请发送成功","申请发送成功！","申请提交成功","申请提交成功！","解密申请发送成功","解密申请已提交","发送申请成功！")))
                        return "submitted";
                }
            }
        } catch (Exception) { return "receipt_unknown"; }
        return "receipt_unknown";
    }
}
