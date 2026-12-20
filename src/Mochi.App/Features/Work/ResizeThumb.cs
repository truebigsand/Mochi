using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Mochi.App.Features.Work;

public sealed class ResizeThumb : Grid
{
    private readonly Rectangle _line;
    private bool _hovered;
    private bool _dragging;
    private double _lastScreenX;

    public event Action<double>? ResizeDelta;
    public event Action? ResizeCompleted;

    public ResizeThumb()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

        _line = new Rectangle
        {
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            Fill = ResolveBrush("MochiBorderBrush"),
        };
        Children.Add(_line);

        PointerEntered += (_, _) =>
        {
            _hovered = true;
            UpdateVisual();
        };
        PointerExited += (_, _) =>
        {
            _hovered = false;
            UpdateVisual();
        };
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += OnCaptureLost;
    }

    public void RefreshVisual() => UpdateVisual();

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        _lastScreenX = point.Position.X + GetTransformOffsetX();
        CapturePointer(e.Pointer);
        UpdateVisual();
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var currentX = e.GetCurrentPoint(this).Position.X + GetTransformOffsetX();
        var delta = currentX - _lastScreenX;
        if (Math.Abs(delta) > 0.01)
        {
            _lastScreenX = currentX;
            ResizeDelta?.Invoke(delta);
        }

        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        UpdateVisual();
        ResizeCompleted?.Invoke();
        e.Handled = true;
    }

    private void OnCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        UpdateVisual();
        ResizeCompleted?.Invoke();
    }

    private double GetTransformOffsetX()
    {
        try
        {
            return TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private void UpdateVisual()
    {
        if (_dragging)
        {
            _line.Width = 2;
            _line.Opacity = 1.0;
            _line.Fill = ResolveBrush("MochiAccentBrush");
        }
        else if (_hovered)
        {
            _line.Width = 2;
            _line.Opacity = 1.0;
            _line.Fill = ResolveBrush("MochiBorderStrongBrush");
        }
        else
        {
            _line.Width = 1;
            _line.Opacity = 0.65;
            _line.Fill = ResolveBrush("MochiBorderStrongBrush");
        }
    }

    private static Brush ResolveBrush(string key)
    {
        if (Application.Current.Resources.TryGetValue(key, out var val) && val is Brush brush)
        {
            return brush;
        }

        foreach (var merged in Application.Current.Resources.MergedDictionaries)
        {
            if (merged.TryGetValue(key, out var inner) && inner is Brush innerBrush)
            {
                return innerBrush;
            }
        }

        return new SolidColorBrush(Microsoft.UI.Colors.Gray);
    }
}
