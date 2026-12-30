using WaveSync.Wpf;
var root = Path.Combine(Path.GetTempPath(), "WaveSync-test-" + Guid.NewGuid());
Directory.CreateDirectory(root);
try
{
    var path = Path.Combine(root, "profiles.json");
    var store = new ProfileStore(path);
    void Check(bool ok, string label) { if (!ok) throw new Exception(label); }
    void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid data was accepted");
    }
    Check(store.Load().Count == 0, "Empty store");
    var devices = new[] { new ProfileDevice("usb", "Logitech", true, 30, 125), new ProfileDevice("bt", "Lenovo", true, 60, 0), new ProfileDevice("hdmi", "Monitor", false, 0, 20) };
    store.Save(new("Dialogue", devices));
    var loaded = new ProfileStore(path).Load().Single();
    Check(loaded.Name == "Dialogue" && loaded.Devices.SequenceEqual(devices), "Round trip");
    store.Save(new("Music", devices));
    store.Save(new("dialogue", devices));
    Check(store.Load().Count == 2, "Case-insensitive replace");
    Reject(() => store.Save(new("Bad", [new("usb", "Test", true, 101, 0)])));
    Reject(() => store.Save(new("Bad", [devices[0], devices[0]])));
    Reject(() => store.Save(new("Bad", [new("usb", "Test", true, 1, 501)])));
    Reject(() => store.Save(new("Bad", [new("usb", "Test", true, double.NaN, 1)])));
    Check(store.Load().Count == 2, "Rejected write preserves file");
    store.Delete("MUSIC");
    Check(store.Load().Count == 1, "Delete");
    File.WriteAllText(path, "{broken");
    try { store.Save(new("New", devices)); throw new Exception("Corruption overwritten"); }
    catch (System.Text.Json.JsonException) { }
    Check(File.ReadAllText(path) == "{broken", "Corruption preserved");
    File.WriteAllText(path, "{\"Version\":2,\"Profiles\":[]}");
    Reject(() => store.Save(new("New", devices)));
    Check(!Directory.EnumerateFiles(root, "*.tmp").Any(), "No temporary files");
    Check(ReleaseUpdater.Compare("v1.2.0-preview.10", "1.2.0-preview.2") > 0, "Numeric preview order");
    Check(ReleaseUpdater.Compare("1.2.0", "1.2.0-preview.99") > 0, "Stable newer than preview");
    Check(ReleaseUpdater.Compare("1.3.0-preview.1", "1.2.9") > 0, "Core version order");
    Check(ReleaseUpdater.ParseVersion("v1.2.0-preview.2/evil") == null, "Unsafe version rejected");
    Check(ReleaseUpdater.ParseVersion("v1.2.0-beta") == null, "Unknown channel rejected");
    var filtered = new ProfileDevice("filter", "Small speaker", true, 42, 17, 150, true, -2, 3, 1, true, 2, true);
    // Restore a valid document after the corruption checks above.
    File.Delete(path);
    store.Save(new("Filtered", [filtered]));
    Check(store.Load().Single().Devices.Single() == filtered, "DSP profile round trip");
    Reject(() => store.Save(new("BadFilter", [filtered with { HighPassHz = 501 }])));
    File.WriteAllText(path, "{\"Version\":1,\"Profiles\":[{\"Name\":\"Legacy\",\"Devices\":[{\"Id\":\"usb\",\"Name\":\"Speaker\",\"Selected\":true,\"Volume\":30,\"Delay\":10}]}]}");
    var legacy = store.Load().Single().Devices.Single();
    Check(legacy.HighPassHz == 0 && !legacy.Protect && !legacy.EqEnabled && legacy.BassDb == 0 && legacy.MidDb == 0 && legacy.TrebleDb == 0 && legacy.DynamicsMode == 0 && !legacy.Leveling, "Legacy defaults to exact bypass");
    Reject(() => store.Save(new("BadEQ", [filtered with { BassDb = 7 }])));
    Reject(() => store.Save(new("BadDynamics", [filtered with { DynamicsMode = 3 }])));
    var lenovo = new RoutingEndpoint("bt", "Lenovo", true, true);
    var cable = new RoutingEndpoint("cable", "CABLE Input (VB-Audio Virtual Cable)", false, false);
    Check(RoutingSetup.Inspect([lenovo]).Stage == RoutingStage.CableUnavailable, "No cable");
    Check(RoutingSetup.Inspect([lenovo, cable]).Stage == RoutingStage.SelectCable, "Cable present, direct default");
    var managed = RoutingSetup.Inspect([lenovo with { IsDefault = false }, cable with { IsDefault = true }]);
    Check(managed.Stage == RoutingStage.ManagedReady && managed.SelectedCount == 1 && managed.SpeakerCount == 1, "Managed source and physical selection");
    Check(RoutingSetup.Inspect([cable]).Stage == RoutingStage.NoDefault, "No default");
    Check(RoutingSetup.Inspect([lenovo, cable with { IsDefault = true }]).Stage == RoutingStage.NoDefault, "Ambiguous defaults");
    Check(!RoutingSetup.IsCableInput("CABLE Output (VB-Audio Virtual Cable)"), "Recording side not recognized");
    Check(!RoutingSetup.IsCableInput("CABLE Input (Other vendor)"), "Other cable not recognized");
    string[] roles = ["bt","bt","bt"];
    string[] ReadRoles()=>roles.ToArray();
    void SetRole(string id,int role)=>roles[role]=id;
    DefaultRoutingTransaction.Switch("bt","cable",ReadRoles,SetRole);
    Check(roles.All(id=>id=="cable"),"verified switch");
    DefaultRoutingTransaction.Switch("cable","bt",ReadRoles,SetRole);
    Check(roles.All(id=>id=="bt"),"verified restore");
    roles[2]="headset"; int writes=0;
    try { DefaultRoutingTransaction.Switch("bt","cable",ReadRoles,(id,role)=>{writes++;SetRole(id,role);}); throw new Exception("split roles accepted"); }
    catch(InvalidOperationException) {}
    Check(writes==0&&roles[2]=="headset","split roles unchanged");
    roles=["bt","bt","bt"];
    try { DefaultRoutingTransaction.Switch("bt","cable",ReadRoles,(id,role)=>{if(id=="cable"&&role==1)throw new IOException("simulated failure");SetRole(id,role);});throw new Exception("partial switch accepted"); }
    catch(InvalidOperationException) {}
    Check(roles.All(id=>id=="bt"),"partial switch rolled back");
    DefaultRoutingTransaction.Switch("bt","cable",ReadRoles,(id,role)=>roles=[id,id,id]);
    Check(roles.All(id=>id=="cable"),"coupled Windows roles");
    var recoveryPath = Path.Combine(root,"routing-recovery.json");
    var recovery = new RoutingRecoveryStore(recoveryPath);
    Check(recovery.Load()==null,"no routing recovery yet");
    recovery.Remember(lenovo);
    var savedRestore = new RoutingRecoveryStore(recoveryPath).Load();
    Check(savedRestore?.Id=="bt" && savedRestore.Name=="Lenovo","routing restore survives restart");
    Check(RoutingRecoveryStore.Find(savedRestore,[lenovo with { IsDefault=false },cable])?.Id=="bt","active recovery");
    Check(RoutingRecoveryStore.Find(savedRestore,[cable])==null,"missing recovery never guesses");
    Check(RoutingRecoveryStore.Find(savedRestore,[lenovo with { Id="different" }])==null,"same name is not same device");
    try { recovery.Remember(cable with { IsDefault=true });throw new Exception("virtual source remembered"); } catch(InvalidDataException) {}
    Check(recovery.Load()?.Id=="bt","invalid restore cannot replace existing record");
    var other=lenovo with { Id="usb",Name="Logitech" };
    recovery.Remember(other);
    Check(recovery.Load()?.Id=="usb","explicit replacement");
    File.WriteAllText(recoveryPath,"{\"Version\":2,\"Id\":\"usb\",\"Name\":\"Logitech\"}");
    Reject(()=>recovery.Load());
    Check(!Directory.EnumerateFiles(root,"*.tmp").Any(),"no temporary recovery files");
    var trial = new AcousticTrial(800,.9,.2,2);
    var summary = AcousticRepeat.Summarize([trial, trial with { Samples=820 }, trial with { Samples=810 }]);
    Check(summary?.MedianMs==101.25 && summary.SpreadMs==2.5,"repeat median and spread");
    Check(AcousticRepeat.Summarize([trial,trial,trial with { Samples=896 }])!=null,"12 ms boundary");
    Check(AcousticRepeat.Summarize([trial,trial,trial with { Samples=897 }])==null,"unstable arrival rejected");
    Check(AcousticRepeat.Summarize([trial,trial])==null,"incomplete trials");
    Check(AcousticRepeat.Summarize([trial,trial,trial with { Score=.61,Competing=.59 }])==null,"ambiguous trial");
    Check(AcousticRepeat.Summarize([trial,trial,trial with { StartBracketMs=10.1 }])==null,"start uncertainty");
    Check(AcousticRepeat.Summarize([trial,trial,trial with { Score=double.NaN }])==null,"nonfinite trial");
    Check(AcousticRepeat.Summarize([trial,trial,trial with { Samples=16001 }])==null,"out of search window");
    var fastSpeaker = new DelayPreviewInput("usb","Logitech",false,65);
    var slowSpeaker = new DelayPreviewInput("bt","Lenovo",false,210);
    var middleSpeaker = new DelayPreviewInput("hdmi","Monitor",false,95);
    var delayPreview = DelayPreview.Build([fastSpeaker,slowSpeaker,middleSpeaker]);
    Check(delayPreview.Error==null && delayPreview.Rows.Select(d=>d.ExtraDelayMs).SequenceEqual(new[]{0,115,145}),"relative suggestions");
    Check(DelayPreview.Build([fastSpeaker with { Direct=true },slowSpeaker]).Error!=null,"fast direct speaker cannot delay");
    Check(DelayPreview.Build([fastSpeaker,slowSpeaker with { Direct=true }]).Error==null,"slow direct reference");
    Check(DelayPreview.Build([fastSpeaker,slowSpeaker with { ArrivalMs=565 }]).Error==null,"500 ms cap inclusive");
    Check(DelayPreview.Build([fastSpeaker,slowSpeaker with { ArrivalMs=565.125 }]).Error!=null,"500 ms cap exceeded");
    Check(DelayPreview.Build([fastSpeaker,fastSpeaker with { Id="USB" }]).Error!=null,"duplicate endpoints");
    Check(DelayPreview.Build([fastSpeaker]).Error!=null,"incomplete comparison");
    Check(DelayPreview.Build([fastSpeaker,slowSpeaker with { ArrivalMs=double.NaN }]).Error!=null,"invalid arrival");
    Check(DelayPreview.Build([fastSpeaker with { Direct=true },slowSpeaker with { Direct=true }]).Error!=null,"ambiguous direct sources");
    TrialDelayState[] currentTrial = [new("usb","Logitech",23),new("bt","Lenovo",12),new("hdmi","Monitor",7)];
    var receipt = CalibrationTrial.Prepare("cable",currentTrial,delayPreview.Rows);
    Check(CalibrationTrial.Matches(receipt,"CABLE",currentTrial,false),"trial snapshot");
    var appliedTrial = receipt.Changes.Select(d=>new TrialDelayState(d.Id,d.Name,d.After)).ToArray();
    Check(CalibrationTrial.Matches(receipt,"cable",appliedTrial,true),"verified applied values");
    Check(!CalibrationTrial.Matches(receipt,"other",appliedTrial,true),"changed source rejects undo");
    Check(!CalibrationTrial.Matches(receipt,"cable",appliedTrial.Take(2).ToArray(),true),"missing endpoint rejects undo");
    Check(!CalibrationTrial.Matches(receipt,"cable",appliedTrial.Select(d=>d.Id=="usb"?d with { DelayMs=d.DelayMs+1 }:d).ToArray(),true),"later edit rejects undo");
    try { CalibrationTrial.Prepare("cable",currentTrial,delayPreview.Rows.Select(d=>d with { Direct=true }).ToArray()); throw new Exception("direct trial accepted"); } catch(InvalidOperationException) {}
    try { CalibrationTrial.Prepare("cable",currentTrial,delayPreview.Rows.Select(d=>d with { ExtraDelayMs=501 }).ToArray()); throw new Exception("invalid trial accepted"); } catch(InvalidOperationException) {}
    var onlyUsb = filtered with { Id="usb", Name="Logitech", Selected=true, Protect=false, EqEnabled=false, DynamicsMode=0, Leveling=false, HighPassHz=0 };
    var offBt = filtered with { Id="bt", Name="Lenovo", Selected=false };
    store.Save(new("USB only",[onlyUsb,offBt]));
    var exact = store.Load().Single(p=>p.Name=="USB only");
    Check(exact.Devices.SequenceEqual(new[]{onlyUsb,offBt}),"exact selection and bypass round trip");
    Check(ProfileSelection.Requested(onlyUsb,false,false,true,false),"saved enabled");
    Check(!ProfileSelection.Requested(offBt,true,false,true,false),"direct default desired off survives");
    Check(ProfileSelection.DisplaySelected(false,true,false),"direct default physically active");
    Check(ProfileSelection.DirectConflict(true,false,false),"direct conflict detected");
    Check(!ProfileSelection.Requested(null,false,false,true,true),"unknown endpoint off after load");
    Check(!ProfileSelection.Requested(null,true,false,true,true),"unknown default not silently requested");
    Check(!ProfileSelection.Requested(onlyUsb,true,true,true,false),"virtual source never a desired speaker");
    Check(ProfileSelection.Requested(null,true,false,false,true),"initial direct default requested");
    var directMemory = ProfileSelection.Remember(offBt with { Selected=true,Volume=70,Delay=0 },offBt,true,false);
    Check(directMemory==offBt,"direct refresh preserves requested off and managed settings");
    Check(!ProfileSelection.Requested(directMemory,false,false,true,false),"managed transition keeps excluded Lenovo off");
    Check(ProfileSelection.CanIncludeDirect("BT", "bt", true, false, false), "manual include of direct Lenovo");
    Check(!ProfileSelection.CanIncludeDirect("bt", "hdmi", true, false, false), "default changed during review");
    Check(!ProfileSelection.CanIncludeDirect("bt", "bt", true, true, false), "cannot include a cable");
    Check(!ProfileSelection.CanIncludeDirect("bt", "bt", false, false, false), "requires current default");
    var included = ProfileSelection.Remember(offBt with { Selected=true,Volume=70,Delay=0 },directMemory,true,true);
    Check(included.Selected && !offBt.Selected && included.Volume == offBt.Volume && included.Delay == offBt.Delay,
        "session choice leaves saved selection, gain and delay intact");
    var savedNow = ProfileSelection.Snapshot([onlyUsb,offBt,new("cable","CABLE Input (VB-Audio Virtual Cable)",true,100,0)]);
    Check(savedNow.SequenceEqual(new[]{onlyUsb,offBt}),"virtual source excluded from snapshot");
    store.Save(new("Lenovo only",[onlyUsb with { Selected=false },offBt with { Selected=true, EqEnabled=false,Protect=false,DynamicsMode=0,Leveling=false,HighPassHz=0 }]));
    var swapped=store.Load().Single(p=>p.Name=="Lenovo only");
    Check(!swapped.Devices[0].Selected && swapped.Devices[1].Selected && !swapped.Devices[1].EqEnabled && !swapped.Devices[1].Protect && !swapped.Devices[1].Leveling && swapped.Devices[1].DynamicsMode==0 && swapped.Devices[1].HighPassHz==0,"switch exact speaker and all bypass states");
    Check(TrayProfiles.Names([new("z",[]),new("A & B",[])]).SequenceEqual(new[]{"A & B","z"}),"sorted tray profile names");
    Check(TrayProfiles.MenuLabel("A & B")=="A && B","literal ampersand in tray menu");
    Check(TrayProfiles.Find(store.Load(),"usb ONLY").Name=="USB only","case insensitive tray selection");
    try { TrayProfiles.Find(store.Load(),"deleted profile");throw new Exception("missing profile accepted"); } catch(InvalidOperationException) {}
    var queueTrend = new QueueTrend();
    QueueReport? queueReport = null;
    for (int i=0;i<=60;i++) queueReport=queueTrend.Add(new(i*500,1,48000,(uint)(2400+i*20),48000,0,2,0));
    Check(queueReport?.ChangeMs>20 && queueReport.State=="queue growing","queue growth over 30 seconds");
    Check(queueTrend.Add(new(30500,1,48000,3600,48000,0,3,0))?.ChangeMs==null,"dropout invalidates trend");
    Check(queueTrend.Add(new(31000,2,48000,3600,48000,0,0,0))?.ChangeMs==null,"renderer replacement invalidates trend");
    Check(queueTrend.Add(new(31500,2,48000,3600,48000,100,0,0))?.ChangeMs==null,"delay edit invalidates trend");
    Check(queueTrend.Add(new(32000,2,0,3600,48000,100,0,0))==null,"invalid rate rejected");
    var steadyQueue=new QueueTrend();
    for(int i=0;i<=60;i++) queueReport=steadyQueue.Add(new(i*500,3,48000,2400,48000,0,0,0));
    Check(queueReport?.ChangeMs==0&&queueReport.State=="roughly steady","steady queue");
    Check(steadyQueue.Add(new(34000,3,48000,2400,48000,0,0,0))?.ChangeMs==null,"sampling gap resets trend");
    var startupExe=Path.Combine(root,"old version","WaveSyncEnhanced.exe");
    var nextExe=Path.Combine(root,"new version","WaveSyncEnhanced.exe");
    var startupCommand=StartupCommand.Build(startupExe,true);
    Check(StartupCommand.TryRead(startupCommand,out var startupPath,out var startMinimized)&&startupPath==startupExe&&startMinimized,"startup path quoting and minimized");
    Check(StartupCommand.TryRead(StartupCommand.Build(startupExe,false),out _,out var visibleStart)&&!visibleStart,"visible startup");
    Check(StartupCommand.Retarget(startupCommand,startupExe,nextExe)==StartupCommand.Build(nextExe,true),"update preserves startup preference");
    Check(StartupCommand.Retarget(null,startupExe,nextExe)==null,"disabled startup remains disabled");
    Check(StartupCommand.Retarget(startupCommand,nextExe,startupExe)==null,"different registered version unchanged");
    Check(!StartupCommand.TryRead(startupCommand+" --unexpected",out _,out _),"unknown arguments rejected");
    Check(!StartupCommand.TryRead("unquoted.exe --startup",out _,out _),"unquoted command rejected");
    try { StartupCommand.Build("WaveSyncEnhanced.exe",true);throw new Exception("relative startup accepted"); } catch(ArgumentException) {}
    var bootStore=new StartupProfileStore(Path.Combine(root,"startup-profile.json"));
    var bootProfile=new SpeakerProfile("Music",[onlyUsb,offBt with { Selected=true }]);
    var bootPref=new StartupProfilePreference(1,"Music",true,"bt",StartupProfilePolicy.Fingerprint(bootProfile));
    Check(bootStore.Load()==null,"startup profile opt-in only");
    bootStore.Save(bootPref);
    Check(bootStore.Load()==bootPref,"startup preference persistence");
    Check(StartupProfilePolicy.BlockReason(bootPref,bootProfile,"bt",false,["usb","bt"])==null,"authorized direct startup");
    Check(StartupProfilePolicy.BlockReason(bootPref,bootProfile,"bt",true,["usb","bt"])!=null,"managed startup requires manual confirmation");
    Check(StartupProfilePolicy.BlockReason(bootPref,bootProfile,"usb",false,["usb","bt"])!=null,"changed default blocks streaming");
    Check(StartupProfilePolicy.BlockReason(bootPref,bootProfile,"bt",false,["bt"])!=null,"missing output blocks streaming");
    Check(StartupProfilePolicy.BlockReason(bootPref,bootProfile with { Devices=[onlyUsb with { BassDb=5 },offBt with { Selected=true }] },"bt",false,["usb","bt"])!=null,"changed enhancement requires renewed authorization");
    Check(StartupProfilePolicy.Fingerprint(bootProfile)==StartupProfilePolicy.Fingerprint(bootProfile with { Devices=bootProfile.Devices.Reverse().ToArray() }),"stable endpoint order fingerprint");
    bootStore.Save(new(1,"Music",false,null,null));
    Check(bootStore.Load()?.AutoPlay==false,"load-only preference");
    bootStore.Save(null);Check(bootStore.Load()==null,"startup preference removed");
    var drift=new DriftController();
    DriftDecision decision=new(0,"");
    for(int i=0;i<=20;i++)decision=drift.Add(new(i*500,1,48000,2400,48000,0,0,0));
    Check(decision.Ppm==0,"drift baseline nominal");
    for(int i=21;i<=31;i++)decision=drift.Add(new(i*500,1,48000,3600,48000,0,0,0));
    Check(decision.Ppm==25,"growing queue speeds up within slew");
    for(int i=32;i<=200;i++)decision=drift.Add(new(i*500,1,48000,6000,48000,0,0,0));
    Check(decision.Ppm==250,"positive correction cap");
    Check(drift.Add(new(100500,1,48000,2400,48000,0,1,0)).Ppm==0,"fault restores nominal");
    var shrink=new DriftController();
    for(int i=0;i<=20;i++)shrink.Add(new(i*500,2,48000,4800,48000,0,0,0));
    for(int i=21;i<=31;i++)decision=shrink.Add(new(i*500,2,48000,2400,48000,0,0,0));
    Check(decision.Ppm==-25,"shrinking queue slows down");
    Check(shrink.Add(new(16000,3,48000,2400,48000,0,0,0)).Ppm==0,"renderer replacement resets");
    Check(shrink.Add(new(20000,3,48000,2400,48000,0,0,0)).Ppm==0,"sampling gap resets");
    string releaseJson=System.Text.Json.JsonSerializer.Serialize(new[]{new{draft=false,tag_name="v1.2.0-preview.9",assets=new[]{new{name="WaveSyncEnhanced-1.2.0-preview.9-win-x64.zip",size=100L},new{name="WaveSyncEnhanced-1.2.0-preview.9-win-x64.zip.sha256",size=66L}}},new{draft=false,tag_name="v1.2.0-preview.25",assets=new[]{new{name="WaveSyncEnhanced-1.2.0-preview.25-win-x64.zip",size=100L},new{name="WaveSyncEnhanced-1.2.0-preview.25-win-x64.zip.sha256",size=66L}}}});
    Check(ReleaseUpdater.SelectRelease(releaseJson,"1.2.0-preview.8")?.Version=="1.2.0-preview.25","numeric latest release selection");
    Check(ReleaseUpdater.SelectRelease(releaseJson,"1.2.0-preview.25")==null,"current version not offered");
    Reject(() => ReleaseUpdater.SelectRelease("""[{"draft":false,"tag_name":"v1.2.0-preview.26","assets":[]}]""", "1.2.0-preview.25"));
    var fixture = typeof(ReleaseUpdater).Assembly.Location;
    var fixtureVersion = ReleaseUpdater.CurrentVersion;
    var offlineZip = Path.Combine(root, $"WaveSyncEnhanced-{fixtureVersion}-win-x64.zip");
    using (var z = System.IO.Compression.ZipFile.Open(offlineZip, System.IO.Compression.ZipArchiveMode.Create))
    {
        using (var target = z.CreateEntry("WaveSyncEnhanced.exe").Open())
        using (var source = File.OpenRead(fixture)) source.CopyTo(target);
        z.CreateEntry("WaveSyncEngine.dll");
    }
    var offlineHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(offlineZip)));
    var installRoot = Path.Combine(root, "offline-versions");
    string Stage(string zip, string hash, string current = "0.0.0") =>
        ReleaseUpdater.StageLocalAsync(zip, hash, current, installRoot).GetAwaiter().GetResult();
    var offlineExe = Stage(offlineZip, offlineHash);
    Check(File.Exists(offlineExe) && File.Exists(Path.Combine(Path.GetDirectoryName(offlineExe)!, "WaveSyncEngine.dll")), "offline staging");
    Reject(() => Stage(offlineZip, new string('0',64)));
    Reject(() => Stage(offlineZip, offlineHash, fixtureVersion));
    var renamed = Path.Combine(root, "WaveSyncEnhanced-99.0.0-win-x64.zip");
    File.Copy(offlineZip, renamed);
    Reject(() => Stage(renamed, offlineHash));
    var handler = new StalledDownload();
    using (var client = new HttpClient(handler))
    {
        var release = new UpdateRelease("v1.0.0", "1.0.0", "test.zip", "test.zip.sha256");
        try
        {
            ReleaseUpdater.DownloadAsync(release, client, installRoot, TimeSpan.FromSeconds(1))
                .WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            throw new Exception("Stalled ZIP accepted.");
        }
        catch (OperationCanceledException) { Check(handler.Body.Started, "deadline reached after headers"); }
    }
    Check(Directory.GetDirectories(installRoot).Length == 1 && File.Exists(offlineExe), "failure preserves previous install");
    var aliasPath = Path.Combine(root,"aliases.json");
    var aliases = new SpeakerAliases(aliasPath);
    Check(aliases.Load().Count == 0,"empty speaker aliases");
    aliases.Save("usb","Desk speakers");
    aliases.Save("bt","Lenovo C02");
    Check(aliases.Load()["USB"] == "Desk speakers" && aliases.Load()["bt"] == "Lenovo C02","speaker names persist by endpoint ID");
    aliases.Save("usb",null);
    Check(!aliases.Load().ContainsKey("usb") && aliases.Load().Count == 1,"restore Windows name");
    Reject(() => aliases.Save("bt","bad\nname"));
    Check(aliases.Load()["bt"] == "Lenovo C02","invalid alias leaves file intact");
    File.WriteAllText(aliasPath,"{broken");
    try { aliases.Save("bt","New"); throw new Exception("Corruption overwritten"); }
    catch (System.Text.Json.JsonException) { }
    Check(File.ReadAllText(aliasPath) == "{broken","corrupt alias file preserved");

    var stressStore = new ProfileStore(Path.Combine(root, "stress.json"));
    for (int i = 0; i < 1000; i++)
    {
        var endpoints = Enumerable.Range(0, 32).Select(j => filtered with {
            Id = $"speaker-{j}", Selected = (i+j)%2 == 0, Volume = (i+j)%101,
            Delay = (i+11*j)%501, DynamicsMode = i%3, BassDb = j%13-6,
            EqEnabled = i%3 == 1, Leveling = i%4 == 2
        }).ToArray();
        stressStore.Save(new("Desk", endpoints));
        Check(stressStore.Load().Single().Devices.SequenceEqual(endpoints), "32-speaker profile churn");
    }
    var longSession = new DriftController();
    var history = new QueueTrend();
    for (int i = 0; i < 172800; ++i)
    {
        var sample = new QueueReading(500L*i, 1+(ulong)i/7200, 48000, (uint)(2400+i%1600),
            48000, 0, (ulong)i/3600, 0);
        var control = longSession.Add(sample);
        Check(history.Add(sample) != null && Math.Abs(control.Ppm) <= DriftController.Limit, "24h controller bounds");
        if (i%3600 == 0) Check(control.Ppm == 0, "reset on simulated fault");
    }
    Console.WriteLine("Passed 1,000 profile rewrites and 24 simulated hours of queue telemetry.");
    Console.WriteLine("Profile store, DSP, routing setup and update version checks passed.");
}
finally { Directory.Delete(root, true); }


sealed class StalledDownload : HttpMessageHandler
{
    public readonly StalledBody Body = new();
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = request.RequestUri!.AbsolutePath.EndsWith(".sha256", StringComparison.Ordinal)
                ? new StringContent(new string('0', 64)) : new StreamContent(Body)
        });
}

sealed class StalledBody : MemoryStream
{
    public bool Started { get; private set; }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Started = true;
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }
}
