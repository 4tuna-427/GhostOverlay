using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GhostOverlay;

/// <summary>
/// クリップした画面領域の静止画を最前面に表示する軽量オーバーレイウィンドウ。
/// 左ドラッグで移動、ホイールで拡大縮小、Ctrl+ホイールで透明度調整、右/中クリックで閉じる。
/// </summary>
public sealed class ClipOverlayForm : Form
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;

    private const float MIN_SCALE = 0.25f;
    private const float MAX_SCALE = 3.0f;
    private const float SCALE_STEP = 0.1f;

    private const double MIN_OPACITY = 0.2;
    private const double MAX_OPACITY = 1.0;
    private const double OPACITY_STEP = 0.1;

    private readonly Bitmap _image;
    private bool _isDragging;
    private Point _dragOffset;
    private float _scale = 1.0f;

    public bool IsClickThrough { get; private set; }

    public ClipOverlayForm(Bitmap image, Point screenLocation)
    {
        _image = image;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Location = screenLocation;
        ClientSize = image.Size;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Cursor = Cursors.SizeAll;
    }

    public void SetClickThrough(bool enabled)
    {
        if (IsClickThrough == enabled)
        {
            return;
        }

        IsClickThrough = enabled;
        int exStyle = GetWindowLong(Handle, GWL_EXSTYLE);
        if (enabled)
        {
            exStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
        }
        else
        {
            exStyle &= ~WS_EX_TRANSPARENT;
        }

        SetWindowLong(Handle, GWL_EXSTYLE, exStyle);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(_image, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));

        var borderColor = IsClickThrough ? Color.Silver : Color.DeepSkyBlue;
        using var borderPen = new Pen(borderColor, 1f);
        e.Graphics.DrawRectangle(borderPen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        int direction = Math.Sign(e.Delta);
        if (direction == 0)
        {
            base.OnMouseWheel(e);
            return;
        }

        if (ModifierKeys.HasFlag(Keys.Control))
        {
            Opacity = Math.Clamp(Opacity + direction * OPACITY_STEP, MIN_OPACITY, MAX_OPACITY);
        }
        else
        {
            _scale = Math.Clamp(_scale + direction * SCALE_STEP, MIN_SCALE, MAX_SCALE);
            ClientSize = new Size(
                Math.Max(16, (int)Math.Round(_image.Width * _scale)),
                Math.Max(16, (int)Math.Round(_image.Height * _scale))
            );
            Invalidate();
        }

        base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button is MouseButtons.Right or MouseButtons.Middle)
        {
            Close();
            return;
        }

        if (e.Button == MouseButtons.Left)
        {
            _isDragging = true;
            _dragOffset = e.Location;
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_isDragging)
        {
            Location = new Point(
                Location.X + (e.X - _dragOffset.X),
                Location.Y + (e.Y - _dragOffset.Y)
            );
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _isDragging = false;
        }
        base.OnMouseUp(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _image.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
