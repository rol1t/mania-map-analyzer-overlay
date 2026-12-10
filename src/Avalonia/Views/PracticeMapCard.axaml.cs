using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ManiaMapAnalyzerOverlay.Avalonia.Views;

public partial class PracticeMapCard : UserControl
{
    public event EventHandler? OpenRequested;

    public PracticeMapCard() => InitializeComponent();

    private void Open_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PracticeMapCardData { CanOpen: true })
        {
            OpenRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            CardDetailsButton.Flyout?.ShowAt(CardDetailsButton);
        }
    }

    private void ChipList_Tapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is PracticeMapCardData { CanOpen: true })
        {
            e.Handled = true;
            OpenRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
