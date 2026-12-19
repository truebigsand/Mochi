using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Mochi.App.Controls;

public enum PetVisualState
{
    Idle,
    Thinking,
    Done,
    WaitingApproval,
    Error,
}

public sealed partial class MochiPetVisual : UserControl
{
    private Storyboard? _stateStoryboard;
    private Storyboard? _blinkStoryboard;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _blinkTimer;
    private PetVisualState _state = PetVisualState.Idle;
    private bool _loaded;

    public MochiPetVisual()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        if (_blinkTimer is null)
        {
            _blinkTimer = DispatcherQueue.CreateTimer();
            _blinkTimer.Interval = TimeSpan.FromSeconds(3.4);
            _blinkTimer.IsRepeating = true;
            _blinkTimer.Tick += (_, _) => Blink();
        }

        _blinkTimer.Start();
        ApplyState(_state);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _loaded = false;
        _blinkTimer?.Stop();
        _stateStoryboard?.Stop();
    }

    public void SetState(PetVisualState state)
    {
        _state = state;
        if (_loaded)
        {
            ApplyState(state);
        }
    }

    private void ApplyState(PetVisualState state)
    {
        _stateStoryboard?.Stop();
        _stateStoryboard = null;
        RootTransform.ScaleX = 1;
        RootTransform.ScaleY = 1;
        RootTransform.TranslateX = 0;
        RootTransform.TranslateY = 0;
        BadgeTransform.ScaleX = 1;
        BadgeTransform.ScaleY = 1;
        EyeLeftTransform.ScaleY = 1;
        EyeRightTransform.ScaleY = 1;
        Badge.Visibility = Visibility.Collapsed;
        switch (state)
        {
            case PetVisualState.Idle:
                _stateStoryboard = Animate();
                AddAnimation(_stateStoryboard, RootTransform, "ScaleX", 1, 1.025, 0.9, autoReverse: true, repeat: RepeatBehavior.Forever);
                AddAnimation(_stateStoryboard, RootTransform, "ScaleY", 1, 1.03, 0.9, autoReverse: true, repeat: RepeatBehavior.Forever);
                break;
            case PetVisualState.Thinking:
                ShowBadge("…", "#D98A2B");
                _stateStoryboard = Animate();
                AddAnimation(_stateStoryboard, RootTransform, "TranslateY", 0, -4, 0.45, autoReverse: true, repeat: RepeatBehavior.Forever);
                break;
            case PetVisualState.WaitingApproval:
                ShowBadge("!", "#D98A2B");
                _stateStoryboard = Animate();
                AddAnimation(_stateStoryboard, BadgeTransform, "ScaleX", 0.88, 1.12, 0.55, autoReverse: true, repeat: RepeatBehavior.Forever);
                AddAnimation(_stateStoryboard, BadgeTransform, "ScaleY", 0.88, 1.12, 0.55, autoReverse: true, repeat: RepeatBehavior.Forever);
                break;
            case PetVisualState.Done:
                ShowBadge("✓", "#4E9A6A");
                _stateStoryboard = Animate();
                AddAnimation(_stateStoryboard, RootTransform, "ScaleX", 1, 1.12, 0.22, autoReverse: true, repeat: new RepeatBehavior(2));
                AddAnimation(_stateStoryboard, RootTransform, "ScaleY", 1, 1.12, 0.22, autoReverse: true, repeat: new RepeatBehavior(2));
                break;
            case PetVisualState.Error:
                ShowBadge("!", "#D05050");
                _stateStoryboard = Animate();
                AddAnimation(_stateStoryboard, RootTransform, "TranslateX", 0, -3, 0.07, autoReverse: true, repeat: RepeatBehavior.Forever);
                break;
        }

        _stateStoryboard?.Begin();
    }

    private void ShowBadge(string text, string color)
    {
        BadgeText.Text = text;
        Badge.Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, Convert.ToByte(color[1..3], 16), Convert.ToByte(color[3..5], 16), Convert.ToByte(color[5..7], 16)));
        Badge.Visibility = Visibility.Visible;
    }

    private static Storyboard Animate() => new();

    private static void AddAnimation(Storyboard storyboard, DependencyObject target, string property, double from, double to, double seconds, bool autoReverse, RepeatBehavior repeat)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = new Duration(TimeSpan.FromSeconds(seconds)),
            AutoReverse = autoReverse,
            RepeatBehavior = repeat,
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }

    private void Blink()
    {
        if (!IsLoaded || _state is PetVisualState.Error)
        {
            return;
        }

        _blinkStoryboard?.Stop();
        _blinkStoryboard = Animate();
        AddAnimation(_blinkStoryboard, EyeLeftTransform, "ScaleY", 1, 0.12, 0.08, autoReverse: true, repeat: new RepeatBehavior(1));
        AddAnimation(_blinkStoryboard, EyeRightTransform, "ScaleY", 1, 0.12, 0.08, autoReverse: true, repeat: new RepeatBehavior(1));
        _blinkStoryboard.Begin();
    }
}
