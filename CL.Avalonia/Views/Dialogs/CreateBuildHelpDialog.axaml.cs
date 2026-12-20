using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CL_CLegendary_Launcher_.Avalonia.Views;

namespace CL_CLegendary_Launcher_.Avalonia.Views.Dialogs
{
    public partial class CreateBuildHelpDialog : Window
    {
        private const int StepCount = 3;
        private int _currentStep;

        public CreateBuildHelpDialog()
        {
            InitializeComponent();
            ShowStep(0);
        }

        private static readonly string[] StepTitles =
        {
            "Крок 1. Перейдіть на вкладку «Збірки»",
            "Крок 2. Створіть збірку",
            "Крок 3. Запустіть або оберіть збірку"
        };

        private static readonly string[] StepDescriptions =
        {
            "У верхній панелі натисніть «Збірки».",
            "На вкладці «Збірки» натисніть «Створити збірку» і виберіть тип (Vanilla, OptiFine або моди).",
            "Після створення збірка з'явиться на «Головній» — оберіть її у спискі тут або запустіть її з вкладки «Збірки»."
        };

        private void ShowStep(int index)
        {
            if (index < 0 || index >= StepCount) return;

            _currentStep = index;

            StepIconGlobe.IsVisible = index == 0;
            StepIconAdd.IsVisible = index == 1;
            StepIconPlay.IsVisible = index == 2;

            StepNumberText.Text = ((index + 1)).ToString();
            StepTitle.Text = StepTitles[index];
            StepDesc.Text = StepDescriptions[index];
            StepCounter.Text = $"Крок {index + 1} з {StepCount}";
            BtnPrev.IsVisible = index > 0;
            BtnNext.IsVisible = index < StepCount - 1;
            BtnGoToBuilds.IsVisible = index == StepCount - 1;
        }

        private void BtnPrev_Click(object? sender, RoutedEventArgs e)
        {
            ShowStep(_currentStep - 1);
        }

        private void BtnNext_Click(object? sender, RoutedEventArgs e)
        {
            ShowStep(_currentStep + 1);
        }

        private void BtnClose_Click(object? sender, RoutedEventArgs e) => Close();

        private void BtnGoToBuilds_Click(object? sender, RoutedEventArgs e)
        {
            if (TopLevel.GetTopLevel(this) is CL_Main main)
            {
                main.NavigationService.NavigateToModPacks();
            }
            Close();
        }
    }
}
