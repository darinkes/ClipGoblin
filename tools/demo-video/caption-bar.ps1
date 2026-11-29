param([string]$CaptionFile)
# A caption bar for the demo video: always on top at the bottom of the screen, never takes the focus.
# Left click: next caption. Right click: previous one. Middle click: close.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$references = @('System.Windows.Forms', 'System.Windows.Forms.Primitives', 'System.Drawing', 'System.Drawing.Primitives',
  'System.Drawing.Common', 'System.ComponentModel.Primitives', 'System.Private.Windows.Core', 'System.Runtime', 'System.Linq',
  'System.Collections', 'Microsoft.Win32.Primitives')
Add-Type -ReferencedAssemblies $references -TypeDefinition @"
using System;
using System.Drawing;
using System.Windows.Forms;

public sealed class CaptionBar : Form
{
    private readonly string[] _captions;
    private readonly Label _text = new Label();
    private readonly Label _counter = new Label();
    private int _index;

    public CaptionBar(string[] captions)
    {
        _captions = captions;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(23, 18, 33);
        TopMost = true;
        ShowInTaskbar = false;
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Width = Math.Min(1400, area.Width - 80);
        Height = 96;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Bottom - Height - 16;

        _text.Dock = DockStyle.Fill;
        _text.ForeColor = Color.White;
        _text.Font = new Font("Segoe UI", 18f, FontStyle.Regular);
        _text.TextAlign = ContentAlignment.MiddleCenter;
        _text.Padding = new Padding(24, 0, 24, 0);
        _counter.Dock = DockStyle.Right;
        _counter.Width = 70;
        _counter.ForeColor = Color.FromArgb(130, 200, 90);
        _counter.Font = new Font("Segoe UI", 10f);
        _counter.TextAlign = ContentAlignment.MiddleCenter;
        Controls.Add(_text);
        Controls.Add(_counter);
        foreach (Control control in new Control[] { this, _text, _counter })
        {
            control.MouseUp += OnClick;
        }

        Show(0);
    }

    // Shown and clicked without taking the focus from the browser or the app being recorded.
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000008 | 0x00000080; // NOACTIVATE, TOPMOST, TOOLWINDOW
            return parameters;
        }
    }

    private void OnClick(object sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { Show(_index + 1); }
        else if (e.Button == MouseButtons.Right) { Show(_index - 1); }
        else if (e.Button == MouseButtons.Middle) { Close(); }
    }

    private void Show(int index)
    {
        _index = Math.Max(0, Math.Min(_captions.Length - 1, index));
        _text.Text = _captions[_index];
        _counter.Text = (_index + 1) + " / " + _captions.Length;
    }
}
"@
$captions = Get-Content $CaptionFile -Encoding utf8 | Where-Object { $_.Trim() }
[System.Windows.Forms.Application]::EnableVisualStyles()
[System.Windows.Forms.Application]::Run((New-Object CaptionBar (, [string[]]$captions)))
