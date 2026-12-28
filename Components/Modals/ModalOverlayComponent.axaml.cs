using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;

namespace Quell.Components;

/// <summary>
/// Universal responsive modal backdrop, dialog card chrome, and GPU-gated entrance container
/// shared by all modal dialogs in Quell. Implemented as a templated <see cref="ContentControl"/>
/// so child modal markup flows naturally through <see cref="ContentControl.Content"/> with full
/// logical-tree and DataContext propagation.
/// </summary>
public partial class ModalOverlayComponent : ContentControl
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, bool>(nameof(IsOpen), false);

    public static readonly StyledProperty<ICommand?> CloseCommandProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, ICommand?>(nameof(CloseCommand));

    public static readonly StyledProperty<bool> CloseOnBackdropClickProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, bool>(nameof(CloseOnBackdropClick), true);

    public static readonly StyledProperty<double> DialogMaxWidthProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, double>(nameof(DialogMaxWidth), 520.0);

    public static readonly StyledProperty<double> DialogMaxHeightProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, double>(nameof(DialogMaxHeight), double.PositiveInfinity);

    public static readonly StyledProperty<Thickness> DialogMarginProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, Thickness>(nameof(DialogMargin), new Thickness(14));

    public static readonly StyledProperty<VerticalAlignment> DialogVerticalAlignmentProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, VerticalAlignment>(nameof(DialogVerticalAlignment), VerticalAlignment.Center);

    public static readonly StyledProperty<bool> UseSurfaceBackgroundProperty =
        AvaloniaProperty.Register<ModalOverlayComponent, bool>(nameof(UseSurfaceBackground), false);

    private Border? _backdropPart;
    private Border? _dialogCardPart;
    private Avalonia.Controls.Presenters.ContentPresenter? _contentPresenterPart;

    static ModalOverlayComponent()
    {
        IsOpenProperty.Changed.AddClassHandler<ModalOverlayComponent>((owner, e) =>
        {
            bool isOpen = e.GetNewValue<bool>();
            owner.Classes.Set("modal-open", isOpen);
            owner.IsVisible = isOpen;
        });
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public ICommand? CloseCommand
    {
        get => GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }

    public bool CloseOnBackdropClick
    {
        get => GetValue(CloseOnBackdropClickProperty);
        set => SetValue(CloseOnBackdropClickProperty, value);
    }

    public double DialogMaxWidth
    {
        get => GetValue(DialogMaxWidthProperty);
        set => SetValue(DialogMaxWidthProperty, value);
    }

    public double DialogMaxHeight
    {
        get => GetValue(DialogMaxHeightProperty);
        set => SetValue(DialogMaxHeightProperty, value);
    }

    public Thickness DialogMargin
    {
        get => GetValue(DialogMarginProperty);
        set => SetValue(DialogMarginProperty, value);
    }

    public VerticalAlignment DialogVerticalAlignment
    {
        get => GetValue(DialogVerticalAlignmentProperty);
        set => SetValue(DialogVerticalAlignmentProperty, value);
    }

    public bool UseSurfaceBackground
    {
        get => GetValue(UseSurfaceBackgroundProperty);
        set => SetValue(UseSurfaceBackgroundProperty, value);
    }

    internal Border? DialogCardPart => _dialogCardPart;
    internal Avalonia.Controls.Presenters.ContentPresenter? ContentPresenterPart => _contentPresenterPart;

    public ModalOverlayComponent()
    {
        InitializeComponent();
        Classes.Set("modal-open", IsOpen);
        IsVisible = IsOpen;
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_backdropPart != null)
        {
            _backdropPart.PointerPressed -= OnBackdropPointerPressed;
        }

        base.OnApplyTemplate(e);

        _backdropPart = e.NameScope.Find<Border>("PART_Backdrop");
        _dialogCardPart = e.NameScope.Find<Border>("PART_DialogCard");
        _contentPresenterPart = e.NameScope.Find<Avalonia.Controls.Presenters.ContentPresenter>("PART_ContentPresenter");

        if (_backdropPart != null)
        {
            _backdropPart.PointerPressed += OnBackdropPointerPressed;
        }
    }

    public void DismissFromBackdrop()
    {
        if (!CloseOnBackdropClick)
        {
            return;
        }

        if (CloseCommand != null && CloseCommand.CanExecute(null))
        {
            CloseCommand.Execute(null);
        }
        else
        {
            IsOpen = false;
        }
    }

    private void OnBackdropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        DismissFromBackdrop();
    }
}
