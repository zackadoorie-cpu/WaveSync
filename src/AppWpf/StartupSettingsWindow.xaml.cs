using System;
using System.Windows;
using MessageBox=System.Windows.MessageBox;

namespace WaveSync.Wpf;
public partial class StartupSettingsWindow : Window
{
    public StartupSettingsWindow()
    {
        InitializeComponent();
        try
        {
            var existing=WindowsStartup.Read();
            var valid=StartupCommand.TryRead(existing,out var exe,out var minimized);
            StartBox.IsChecked=existing!=null;
            MinimizedBox.IsChecked=valid?minimized:true;
            RegistrationText.Text=existing==null?"Not registered for startup.":
                valid&&string.Equals(exe,WindowsStartup.CurrentExe,StringComparison.OrdinalIgnoreCase)
                ?"Registered for this version.": "Existing startup entry points elsewhere or is unrecognized. Apply to replace or remove it.";
            MinimizedBox.IsEnabled=StartBox.IsChecked==true;
        }
        catch(Exception ex)
        {
            RegistrationText.Text=$"Startup settings unavailable: {ex.Message}";
            StartBox.IsEnabled=MinimizedBox.IsEnabled=ApplyBtn.IsEnabled=false;
        }
    }
    private void OnStartChanged(object sender,RoutedEventArgs e)=>MinimizedBox.IsEnabled=StartBox.IsChecked==true;
    private void OnApply(object sender,RoutedEventArgs e)
    {
        try
        {
            WindowsStartup.Configure(StartBox.IsChecked==true,MinimizedBox.IsChecked==true);
            DialogResult=true;
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Startup setting not verified",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
