using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MessageBox=System.Windows.MessageBox;

namespace WaveSync.Wpf;
public partial class StartupSettingsWindow : Window
{
    private readonly SpeakerProfile[] _profiles;
    private readonly string? _sourceId;
    private readonly bool _virtualSource;
    private readonly string[] _active;
    private readonly StartupProfileStore _store=StartupProfileStore.Local();
    private bool _initializing=true;
    internal StartupSettingsWindow(SpeakerProfile[] profiles,string? sourceId,bool virtualSource,string[] active)
    {
        _profiles=profiles;_sourceId=sourceId;_virtualSource=virtualSource;_active=active;
        InitializeComponent();
        try
        {
            var existing=WindowsStartup.Read();
            var valid=StartupCommand.TryRead(existing,out var exe,out var minimized);
            StartBox.IsChecked=existing!=null;
            MinimizedBox.IsChecked=valid?minimized:true;
            StartupProfileBox.ItemsSource=TrayProfiles.Names(profiles);
            var saved=_store.Load();
            var chosen=profiles.FirstOrDefault(p=>string.Equals(p.Name,saved?.ProfileName,StringComparison.OrdinalIgnoreCase));
            LoadProfileBox.IsChecked=chosen!=null;
            StartupProfileBox.SelectedItem=chosen?.Name;
            AutoPlayBox.IsChecked=saved!=null&&chosen!=null&&StartupProfilePolicy.BlockReason(saved,chosen,sourceId,virtualSource,active)==null;
            RegistrationText.Text=existing==null?"Not registered for startup.":
                valid&&string.Equals(exe,WindowsStartup.CurrentExe,StringComparison.OrdinalIgnoreCase)
                ?"Registered for this version.": "Existing startup entry points elsewhere or is unrecognized. Apply to replace or remove it.";
            if(saved!=null&&chosen==null)RegistrationText.Text+=" Saved startup profile is missing; select another.";
            if(saved?.AutoPlay==true&&AutoPlayBox.IsChecked!=true)RegistrationText.Text+=" Automatic streaming needs renewed approval.";
            _initializing=false;
            UpdateControls();
        }
        catch(Exception ex)
        {
            RegistrationText.Text=$"Startup settings unavailable: {ex.Message}";
            StartBox.IsEnabled=MinimizedBox.IsEnabled=LoadProfileBox.IsEnabled=StartupProfileBox.IsEnabled=AutoPlayBox.IsEnabled=ApplyBtn.IsEnabled=false;
        }
    }
    private void UpdateControls()
    {
        if(_initializing)return;
        var enabled=StartBox.IsChecked==true;
        MinimizedBox.IsEnabled=LoadProfileBox.IsEnabled=enabled;
        StartupProfileBox.IsEnabled=enabled&&LoadProfileBox.IsChecked==true;
        var chosen=_profiles.FirstOrDefault(p=>p.Name==(StartupProfileBox.SelectedItem as string));
        bool eligible=false;
        if(chosen!=null&&_sourceId!=null)
        {
            var candidate=new StartupProfilePreference(1,chosen.Name,true,_sourceId,StartupProfilePolicy.Fingerprint(chosen));
            eligible=StartupProfilePolicy.BlockReason(candidate,chosen,_sourceId,_virtualSource,_active)==null;
        }
        AutoPlayBox.IsEnabled=StartupProfileBox.IsEnabled&&eligible;
        if(!AutoPlayBox.IsEnabled)AutoPlayBox.IsChecked=false;
    }
    private void OnStartChanged(object sender,RoutedEventArgs e)=>UpdateControls();
    private void OnProfileChanged(object sender,SelectionChangedEventArgs e)
    {
        if(_initializing)return;
        AutoPlayBox.IsChecked=false;
        UpdateControls();
    }
    private void OnApply(object sender,RoutedEventArgs e)
    {
        try
        {
            StartupProfilePreference? preference=null;
            if(StartBox.IsChecked==true&&LoadProfileBox.IsChecked==true)
            {
                var chosen=_profiles.FirstOrDefault(p=>p.Name==(StartupProfileBox.SelectedItem as string))
                    ??throw new InvalidOperationException("Choose a saved startup profile.");
                var play=AutoPlayBox.IsEnabled&&AutoPlayBox.IsChecked==true;
                preference=new(1,chosen.Name,play,play?_sourceId:null,play?StartupProfilePolicy.Fingerprint(chosen):null);
                if(play)
                {
                    var reason=StartupProfilePolicy.BlockReason(preference,chosen,_sourceId,_virtualSource,_active);
                    if(reason!=null)throw new InvalidOperationException(reason);
                    if(MessageBox.Show(this,$"Allow WaveSync to start multi-output automatically at Windows sign-in using {chosen.Name}? Audio may become audible immediately at the saved output gains. Review the profile and physical speaker volumes first. No default routing or Windows master volume will change.","Authorize startup streaming",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                }
            }
            // Remove old automatic-streaming authorization first so an error
            // cannot leave an unapproved combination of registration and profile.
            _store.Save(null);
            WindowsStartup.Configure(StartBox.IsChecked==true,MinimizedBox.IsChecked==true);
            _store.Save(preference);
            DialogResult=true;
        }
        catch(Exception ex){MessageBox.Show(this,$"{ex.Message}\nStartup registration may have changed; reopen settings to verify. The old automatic-streaming authorization is not restored.","Startup setting not verified",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}
