using System.ComponentModel;
using System.Windows;
using GddStudio.ViewModels;

namespace GddStudio;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.ConfirmCloseEditor = Editor.ConfirmClose;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.EditingDocument)) Editor.Load(vm.EditingDocument);
            else if (e.PropertyName == nameof(MainViewModel.EditingLockedBy)) Editor.ApplyLock();
        };
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Editor.ConfirmClose()) e.Cancel = true;
        base.OnClosing(e);
    }
}
