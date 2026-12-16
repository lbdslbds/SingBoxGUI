using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SingBoxConfigGUI.Services;
using Windows.UI;

namespace SingBoxConfigGUI.Controls;

public sealed partial class GlowingConnectButton : UserControl
{
    private ConnectionState _state = ConnectionState.Disconnected;
    private bool _isHovered = false;
    private bool _isPressed = false;

    public event RoutedEventHandler? Click;

    public ConnectionState State
    {
        get => _state;
        set
        {
            _state = value;
            UpdateVisualState();
        }
    }

    public GlowingConnectButton()
    {
        this.InitializeComponent();
        this.Loaded += (s, e) => UpdateVisualState();
        this.ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    private void UpdateVisualState()
    {
        switch (_state)
        {
            case ConnectionState.Connected:
                VisualStateManager.GoToState(this, "Connected", false);

                // 翠绿色主体与光晕
                GlowInnerStop.Color = Color.FromArgb(0x60, 0x2E, 0xCC, 0x71);
                GlowMidStop.Color = Color.FromArgb(0x20, 0x2E, 0xCC, 0x71);
                GlowEllipse.Opacity = 0.6;
                PulseStoryboard.Begin();
                break;

            case ConnectionState.Connecting:
            case ConnectionState.Disconnecting:
                VisualStateManager.GoToState(this, "Pending", false);
                PulseStoryboard.Stop();
                GlowInnerStop.Color = Color.FromArgb(0x50, 0xF1, 0xC4, 0x0F);
                GlowMidStop.Color = Color.FromArgb(0x15, 0xF1, 0xC4, 0x0F);
                GlowEllipse.Opacity = 0.5;
                break;

            case ConnectionState.Disconnected:
            default:
                VisualStateManager.GoToState(this, _isHovered ? "Hover" : "Idle", false);
                PulseStoryboard.Stop();
                GlowEllipse.Opacity = _isHovered ? 0.25 : 0;
                GlowInnerStop.Color = Color.FromArgb(0x40, 0x88, 0x88, 0x88);
                GlowMidStop.Color = Color.FromArgb(0x10, 0x88, 0x88, 0x88);
                break;
        }
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _isHovered = true;
        UpdateVisualState();
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isHovered = false;
        _isPressed = false;
        UpdateVisualState();
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isPressed = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_isPressed)
        {
            _isPressed = false;
            Click?.Invoke(this, new RoutedEventArgs());
        }
    }
}
