using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Modals;

/// <summary>
/// Modal dialog for upgrading to premium plans with license key verification.
/// </summary>
public partial class UpgradeModal : UserControl
{
    private UpgradeModalViewModel? _subscribedVm;

    public UpgradeModal()
    {
        InitializeComponent();

        // Handle success animation when verification succeeds
        DataContextChanged += (_, _) =>
        {
            // Unsubscribe from previous ViewModel to prevent memory leaks
            if (_subscribedVm != null)
            {
                _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
                _subscribedVm = null;
            }

            if (DataContext is UpgradeModalViewModel vm)
            {
                _subscribedVm = vm;
                vm.PropertyChanged += OnViewModelPropertyChanged;
            }
        };
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not UpgradeModalViewModel vm) return;

        if (e.PropertyName == nameof(UpgradeModalViewModel.IsVerificationSuccess))
        {
            if (vm.IsVerificationSuccess)
                PlaySuccessAnimation();
            else
                ResetSuccessAnimation();
        }
        else if (e.PropertyName == nameof(UpgradeModalViewModel.ShowContinueButton))
        {
            if (vm.ShowContinueButton)
                PlayContinueButtonAnimation();
        }
        else if (e.PropertyName == nameof(UpgradeModalViewModel.IsYearlyBilling))
        {
            PlayPriceSwapAnimation(vm.IsYearlyBilling);
        }
    }

    /// <summary>
    /// Slides the Premium and payroll prices in from the side the billing toggle moved toward,
    /// mirroring the website's cycle switch. Only the two paid cards animate, since the
    /// Free card's $0 never changes.
    /// </summary>
    private async void PlayPriceSwapAnimation(bool toYearly)
    {
        try
        {
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (PremiumPriceBlock == null || PayrollPriceBlock == null)
                    return;

                // Annual is the right-hand tab, so its price enters from the right.
                var startX = toYearly ? 16.0 : -16.0;

                var animation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(260),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(OpacityProperty, 0.0),
                                new Setter(TranslateTransform.XProperty, startX)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(OpacityProperty, 1.0),
                                new Setter(TranslateTransform.XProperty, 0.0)
                            }
                        }
                    }
                };

                await Task.WhenAll(animation.RunAsync(PremiumPriceBlock), animation.RunAsync(PayrollPriceBlock));
            });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "PlayPriceSwapAnimation");
        }
    }

    private void ResetSuccessAnimation()
    {
        Dispatcher.UIThread.Post(() =>
        {
            // Reset circle
            if (SuccessCircle?.RenderTransform is ScaleTransform circleScale)
            {
                circleScale.ScaleX = 0;
                circleScale.ScaleY = 0;
            }

            // Reset glow
            if (SuccessGlow?.RenderTransform is ScaleTransform glowScale)
            {
                glowScale.ScaleX = 0;
                glowScale.ScaleY = 0;
            }

            // Reset text
            if (SuccessTextPanel != null)
            {
                SuccessTextPanel.Opacity = 0;
                if (SuccessTextPanel.RenderTransform is TranslateTransform textTranslate)
                {
                    textTranslate.Y = 20;
                }
            }

            if (ContinueButtonPanel != null)
            {
                ContinueButtonPanel.Opacity = 0;
                if (ContinueButtonPanel.RenderTransform is TranslateTransform buttonTranslate)
                {
                    buttonTranslate.Y = 20;
                }
            }
        }, DispatcherPriority.Background);
    }

    private async void PlaySuccessAnimation()
    {
        try
        {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            // Animate the glow first
            if (SuccessGlow != null)
            {
                var glowAnimation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(600),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(ScaleTransform.ScaleXProperty, 0.0),
                                new Setter(ScaleTransform.ScaleYProperty, 0.0)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(ScaleTransform.ScaleXProperty, 1.15),
                                new Setter(ScaleTransform.ScaleYProperty, 1.15)
                            }
                        }
                    }
                };
                _ = glowAnimation.RunAsync(SuccessGlow);
            }

            // Animate the success circle with elastic bounce
            if (SuccessCircle != null)
            {
                var circleAnimation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(600),
                    Easing = new ElasticEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(ScaleTransform.ScaleXProperty, 0.0),
                                new Setter(ScaleTransform.ScaleYProperty, 0.0)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(ScaleTransform.ScaleXProperty, 1.0),
                                new Setter(ScaleTransform.ScaleYProperty, 1.0)
                            }
                        }
                    }
                };

                await circleAnimation.RunAsync(SuccessCircle);  // Run on control
            }

            // Animate text panel after circle
            if (SuccessTextPanel != null)
            {
                var textFadeAnimation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(400),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(OpacityProperty, 0.0)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(OpacityProperty, 1.0)
                            }
                        }
                    }
                };
                _ = textFadeAnimation.RunAsync(SuccessTextPanel);

                var textSlideAnimation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(400),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(TranslateTransform.YProperty, 20.0)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(TranslateTransform.YProperty, 0.0)
                            }
                        }
                    }
                };
                      await textSlideAnimation.RunAsync(SuccessTextPanel);  // Run on control
            }
        });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "PlaySuccessAnimation");
        }
    }

    private async void PlayContinueButtonAnimation()
    {
        try
        {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (ContinueButtonPanel != null)
            {
                var fadeAnimation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(400),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(OpacityProperty, 0.0)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(OpacityProperty, 1.0)
                            }
                        }
                    }
                };
                _ = fadeAnimation.RunAsync(ContinueButtonPanel);

                var slideAnimation = new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(400),
                    Easing = new CubicEaseOut(),
                    FillMode = FillMode.Forward,
                    Children =
                    {
                        new KeyFrame
                        {
                            Cue = new Cue(0),
                            Setters =
                            {
                                new Setter(TranslateTransform.YProperty, 20.0)
                            }
                        },
                        new KeyFrame
                        {
                            Cue = new Cue(1),
                            Setters =
                            {
                                new Setter(TranslateTransform.YProperty, 0.0)
                            }
                        }
                    }
                };
                await slideAnimation.RunAsync(ContinueButtonPanel);
            }
        });
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "PlayContinueButtonAnimation");
        }
    }

    private bool _isFormatting;

    private void LicenseKeyTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isFormatting || sender is not TextBox textBox)
            return;

        _isFormatting = true;
        try
        {
            var text = textBox.Text ?? string.Empty;
            var caretIndex = textBox.CaretIndex;

            // Detect if the user just typed a dash (text has a dash that isn't at a formatted position)
            var userTypedDash = caretIndex > 0 && caretIndex <= text.Length
                && text[caretIndex - 1] == '-';

            // Count digits before cursor in original text
            var digitsBeforeCaret = text.Take(caretIndex).Count(char.IsLetterOrDigit);

            // Remove all non-alphanumeric characters and convert to uppercase
            var digitsOnly = new string(text.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

            // Limit to 20 characters
            if (digitsOnly.Length > 20)
                digitsOnly = digitsOnly[..20];

            // Insert dashes every 4 characters
            var formatted = new System.Text.StringBuilder();
            for (int i = 0; i < digitsOnly.Length; i++)
            {
                if (i > 0 && i % 4 == 0)
                    formatted.Append('-');
                formatted.Append(digitsOnly[i]);
            }

            // If user typed a dash at a group boundary, add trailing dash
            // so the caret can advance past it (e.g. "3333" -> "3333-")
            if (userTypedDash && digitsOnly.Length > 0 && digitsOnly.Length % 4 == 0 && digitsOnly.Length < 20)
            {
                formatted.Append('-');
            }

            var formattedText = formatted.ToString();

            // Calculate new caret position based on digits before caret
            var newCaretIndex = 0;
            var digitCount = 0;
            for (int i = 0; i < formattedText.Length && digitCount < digitsBeforeCaret; i++)
            {
                newCaretIndex = i + 1;
                if (char.IsLetterOrDigit(formattedText[i]))
                    digitCount++;
            }

            // If user typed a dash, advance caret past the next dash in formatted text
            if (userTypedDash && newCaretIndex < formattedText.Length && formattedText[newCaretIndex] == '-')
            {
                newCaretIndex++;
            }

            // Only update text if different to avoid infinite loop
            if (text != formattedText)
            {
                textBox.Text = formattedText;
            }

            textBox.CaretIndex = Math.Min(newCaretIndex, formattedText.Length);
        }
        finally
        {
            _isFormatting = false;
        }
    }
}
