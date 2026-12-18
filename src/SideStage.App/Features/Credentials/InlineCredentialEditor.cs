/*
 * 文件名称：InlineCredentialEditor.cs
 * 文件职责：在设置侧栏内编辑、保存和删除当前 Windows 用户的子会话登录凭据。
 * 生命周期：打开时预填当前 Windows 账户名，密码留空。已保存标志决定删除入口是否可见。
 * 输入边界：提交时清空密码，等待 Windows 验证。失败时在输入行下方提示，保留账户名和所属域。
 */
using System.ComponentModel;
using SideStage.Windows.RemoteDesktop;

namespace SideStage.App;

internal sealed class InlineCredentialEditor : PaperScrollPage
{
    private readonly TextBox _account = new() { Text = Environment.UserName };
    private readonly TextBox _password = new(), _domain = new();
    private readonly SettingsSwitch _advanced;
    private readonly CredentialSaveCheck _check;
    private readonly SettingsList _fields = new();
    private readonly SettingsActionRow _submit;
    private readonly SettingsCaption _hint;
    private readonly LinkLabel _help;
    private readonly SettingsCaption _feedback = new();
    private readonly Action<WindowsChildSessionCredentials> _save;
    private readonly Action _delete;
    private readonly SettingsActionRow _remove;
    private readonly FlowLayoutPanel _confirm = new();

    /// <summary>建立登录凭据设置页。所有入口都提供相同的保存操作，存在保存项时开放删除。</summary>
    internal InlineCredentialEditor(Font font, Font smallFont, bool hasSavedCredentials,
        CredentialSaveCheck check, Action<WindowsChildSessionCredentials> save, Action delete)
    {
        Font = font;
        Dock = DockStyle.Fill;
        _check = check;
        _save = save;
        _delete = delete;
        TableLayoutPanel stack = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1 };
        DrawerMetrics.Bind(stack, () => stack.Padding = DrawerMetrics.Space(stack, 0, 0, 0, 4));
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        SetPageContent(stack);
        stack.Controls.Add(_fields);
        _fields.AddRow(InputRow("账户名", _account, "Windows 账户名"));
        _fields.AddRow(InputRow("密码", _password, "Windows 账户密码", new PasswordVisibilityButton(_password)));
        _advanced = new SettingsSwitch("高级选项（域账户）", font);
        _fields.AddRow(_advanced);
        var domainRow = InputRow("所属域", _domain, "本机账户留空");
        domainRow.Visible = _advanced.Checked;
        _fields.AddRow(domainRow);
        _advanced.CheckedChanged += (_, _) => domainRow.Visible = _advanced.Checked;
        _hint = SettingsCaption.Footnote(CredentialPasswordHelp.PasswordHint, smallFont);
        stack.Controls.Add(_hint);
        foreach (var field in new[] { _account, _password, _domain }) field.TextChanged += ClearError;
        _help = CredentialPasswordHelp.CreateLink(smallFont);
        DrawerMetrics.Margin(_help, PaperFieldSurface.TextInset, 4, PaperFieldSurface.TextInset, 0);
        stack.Controls.Add(_help);
        // 提醒独立于表单错误，用户修改密码时仍能看到连续试错的风险。
        var warning = SettingsCaption.Footnote(CredentialPasswordHelp.LockoutWarning, smallFont);
        warning.ForeColor = Color.FromArgb(137, 65, 52);
        DrawerMetrics.Margin(warning, PaperFieldSurface.TextInset, 10, PaperFieldSurface.TextInset, 0);
        stack.Controls.Add(warning);

        var actions = new SettingsList(6, 2);
        stack.Controls.Add(actions);
        _submit = new SettingsActionRow("保存凭据", font, Submit);
        actions.AddRow(_submit);
        _remove = new SettingsActionRow("删除已保存的凭据", font, (_, _) => SetConfirmation(true))
            { Visible = hasSavedCredentials, ForeColor = Color.FromArgb(137, 65, 52) };
        actions.AddRow(_remove);
        _feedback.AutoSize = true;
        _feedback.Dock = DockStyle.Top;
        DrawerMetrics.Margin(_feedback, PaperFieldSurface.TextInset, 8, PaperFieldSurface.TextInset, 2);
        _feedback.ForeColor = PaperFieldSurface.Ink;
        _feedback.Visible = false;
        _feedback.TextChanged += (_, _) => _feedback.Visible = _feedback.Text.Length > 0;
        stack.Controls.Add(_feedback);
        _confirm.AutoSize = true;
        DrawerMetrics.Margin(_confirm, PaperFieldSurface.TextInset, 4, 0, 0);
        _confirm.Visible = false;
        _confirm.Controls.Add(ConfirmationButton("取消", (_, _) => SetConfirmation(false)));
        _confirm.Controls.Add(ConfirmationButton("确认删除", DeleteSaved));
        stack.Controls.Add(_confirm);
        stack.Controls.Add(SettingsCaption.Footnote("保存后，下次连接可自动登录。凭据仅保存在本机 Windows 凭据管理器，不会上传。", smallFont));
        _password.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Submit(this, EventArgs.Empty);
        };
    }

    /// <summary>创建带有可访问名称的输入行，使用弹性列给长账户名保留编辑空间。</summary>
    private SettingsInputRow InputRow(string name, TextBox input, string placeholder, Button? trailingAction = null)
    {
        input.PlaceholderText = placeholder;
        input.BorderStyle = BorderStyle.None;
        return new SettingsInputRow(name, input, Font, trailingAction);
    }

    /// <summary>为删除确认提供两个键盘可操作的按钮。</summary>
    private Button ConfirmationButton(string caption, EventHandler click)
    {
        PaperCommandButton button = new() { Text = caption, Font = Font };
        DrawerMetrics.Bind(button, () => button.Size = new Size(Math.Max(button.LogicalToDeviceUnits(88),
            button.PreferredSize.Width), DrawerMetrics.RowHeight(button, 32)));
        DrawerMetrics.Margin(button, 3, 3, 3, 3);
        button.Click += click;
        return button;
    }

    /// <summary>切换侧栏内的删除确认，默认焦点落在取消上。</summary>
    private void SetConfirmation(bool show)
    {
        _confirm.Visible = show;
        _feedback.Text = show ? "删除此应用保存的本机登录凭据？" : string.Empty;
        if (show) _confirm.Controls[0].Focus();
        else _remove.Focus();
    }

    /// <summary>仅在用户第二次确认后执行删除，同时清除表单中先前的账户信息。</summary>
    private void DeleteSaved(object? sender, EventArgs e)
    {
        if (!_confirm.Visible) return;
        try
        {
            _delete();
            _account.Clear();
            _domain.Clear();
            _password.Clear();
            _advanced.Checked = false;
            _remove.Visible = _confirm.Visible = false;
            _feedback.Text = "已删除保存项。";
            if (FindForm() is Form form) form.ActiveControl = null;
        }
        catch (Win32Exception ex) { _feedback.Text = ex.Message; }
    }

    /// <summary>在输入区域下方显示原因。小窗口滚动到提示处，避免错误信息藏在活动日志后面。</summary>
    private void ShowError(string message)
    {
        if (IsDisposed || Disposing) return;
        _hint.ForeColor = Color.FromArgb(137, 65, 52);
        _hint.Text = message;
        RestorePosition(CapturePosition(), _hint);
    }

    /// <summary>区分首次填写和替换已有凭据，说明下次连接时会使用哪一份。</summary>
    private void ShowVerificationFailure(string message)
    {
        ShowError(message + (_remove.Visible ? "本次未保存，原有凭据已保留。" : "本次未保存。"));
    }

    /// <summary>开始修改表单时，恢复常规密码说明。</summary>
    private void ClearError(object? sender, EventArgs e)
    {
        if (_hint.Text == CredentialPasswordHelp.PasswordHint) return;
        _hint.ForeColor = Color.FromArgb(101, 85, 67);
        _hint.Text = CredentialPasswordHelp.PasswordHint;
    }

    /// <summary>等待验证期间冻结本次输入和删除操作，保留返回与收起侧栏的入口。</summary>
    private void SetChecking(bool checking)
    {
        _submit.Text = checking ? "正在验证…" : "保存凭据";
        _fields.Enabled = _submit.Enabled = _remove.Enabled = _help.Enabled = !checking;
    }

    /// <summary>按钮和回车共用一次验证。只有原页面仍在，才允许写入本次凭据。</summary>
    private async void Submit(object? sender, EventArgs e)
    {
        if (_confirm.Visible || !_submit.Enabled) return;
        if (_check.IsChecking) { ShowError("上一次验证还在进行，请稍后再保存。"); return; }
        if (string.IsNullOrWhiteSpace(_account.Text)) { _account.Focus(); ShowError("请输入 Windows 账户名。"); return; }
        if (_password.TextLength == 0) { _password.Focus(); ShowError("请输入 Windows 账户密码。"); return; }
        try
        {
            _feedback.Text = string.Empty;
            using var credentials = CredentialInputDialog.ReadFields(_account, _advanced.Checked ? _domain.Text : "", _password);
            SetChecking(true);
            if (await _check.CanSaveAsync(this, credentials, ShowVerificationFailure) && !IsDisposed && Visible)
                _save(credentials);
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception or InvalidOperationException or InvalidDataException
            or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            ShowError(ex.Message);
        }
        finally { if (!IsDisposed && !Disposing) SetChecking(false); }
    }

    /// <summary>侧栏收起或页面销毁时清除编辑中的密码和撤销缓冲区。</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_password.IsDisposed) { _password.Clear(); _password.ClearUndo(); }
        base.Dispose(disposing);
    }
}
