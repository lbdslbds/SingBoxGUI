using System;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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
                ConnectingRing.Visibility = Visibility.Collapsed;
                ConnectingRing.IsActive = false;

                // 翠绿色主体与光晕
                GlowInnerStop.Color = Color.FromArgb(0x60, 0x2E, 0xCC, 0x71);
                GlowMidStop.Color = Color.FromArgb(0x20, 0x2E, 0xCC, 0x71);
                GlowEllipse.Opacity = 0.6;
                PulseStoryboard.Begin();

                OuterRing.Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));
                OuterRing.StrokeThickness = 4;
                CoreDisc.Fill = new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71));

                LogoOuterPath.Fill = new SolidColorBrush(Colors.White);
                LogoInnerPath.Fill = new SolidColorBrush(Colors.White);
                break;

            case ConnectionState.Connecting:
                PulseStoryboard.Stop();
                ConnectingRing.Visibility = Visibility.Visible;
                ConnectingRing.IsActive = true;
                ConnectingRing.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xF1, 0xC4, 0x0F));

                GlowInnerStop.Color = Color.FromArgb(0x50, 0xF1, 0xC4, 0x0F);
                GlowMidStop.Color = Color.FromArgb(0x15, 0xF1, 0xC4, 0x0F);
                GlowEllipse.Opacity = 0.5;

                OuterRing.Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0xF1, 0xC4, 0x0F));
                OuterRing.StrokeThickness = 3;
                CoreDisc.Fill = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"];

                LogoOuterPath.Fill = new SolidColorBrush(Color.FromArgb(0xFF, 0xF1, 0xC4, 0x0F));
                LogoInnerPath.Fill = new SolidColorBrush(Color.FromArgb(0xFF, 0xF1, 0xC4, 0x0F));
                break;

            case ConnectionState.Disconnecting:
                PulseStoryboard.Stop();
                ConnectingRing.Visibility = Visibility.Visible;
                ConnectingRing.IsActive = true;
                ConnectingRing.Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));

                GlowInnerStop.Color = Color.FromArgb(0x50, 0xE6, 0x7E, 0x22);
                GlowMidStop.Color = Color.FromArgb(0x15, 0xE6, 0x7E, 0x22);
                GlowEllipse.Opacity = 0.5;

                OuterRing.Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));
                OuterRing.StrokeThickness = 3;
                CoreDisc.Fill = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"];

                LogoOuterPath.Fill = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));
                LogoInnerPath.Fill = new SolidColorBrush(Color.FromArgb(0xFF, 0xE6, 0x7E, 0x22));
                break;

            case ConnectionState.Disconnected:
            default:
                PulseStoryboard.Stop();
                ConnectingRing.Visibility = Visibility.Collapsed;
                ConnectingRing.IsActive = false;

                GlowEllipse.Opacity = _isHovered ? 0.25 : 0;
                GlowInnerStop.Color = Color.FromArgb(0x40, 0x88, 0x88, 0x88);
                GlowMidStop.Color = Color.FromArgb(0x10, 0x88, 0x88, 0x88);

                OuterRing.Stroke = _isHovered
                    ? new SolidColorBrush(Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71))
                    : new SolidColorBrush(Color.FromArgb(0x40, 0x88, 0x88, 0x88));
                OuterRing.StrokeThickness = _isHovered ? 4 : 3;

                CoreDisc.Fill = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"];

                var logoColor = _isHovered
                    ? Color.FromArgb(0xFF, 0x2E, 0xCC, 0x71)
                    : Color.FromArgb(0xFF, 0x88, 0x88, 0x88);
                LogoOuterPath.Fill = new SolidColorBrush(logoColor);
                LogoInnerPath.Fill = new SolidColorBrush(logoColor);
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
