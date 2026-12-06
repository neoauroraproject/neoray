using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Neoray.App.Motion;

public static class MotionSystem
{
    public static readonly TimeSpan Micro = TimeSpan.FromMilliseconds(120);
    public static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan Medium = TimeSpan.FromMilliseconds(320);
    public static readonly TimeSpan Page = TimeSpan.FromMilliseconds(400);

    /// <summary>When false, transitions are skipped so the UI snaps instantly.</summary>
    public static bool IsEnabled { get; set; } = true;

    public static Animation FadeSlideIn(double fromY = 12)
    {
        return new Animation
        {
            Duration = Page,
            Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 0d),
                        new Setter(TranslateTransform.YProperty, fromY)
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 1d),
                        new Setter(TranslateTransform.YProperty, 0d)
                    }
                }
            }
        };
    }

    public static async void PlayAsync(Animatable target, Animation animation)
    {
        if (!IsEnabled)
            return;

        try
        {
            await animation.RunAsync(target);
        }
        catch
        {
            // ignore cancelled animations
        }
    }
}
