# PROTOTYPE • сборка диагностического окна. Запуск из корня Cliplet.
$ErrorActionPreference='Stop'
$root='C:\Program Files\dotnet\shared'
$refs=@{}
foreach($dir in @('Microsoft.NETCore.App','Microsoft.WindowsDesktop.App')){
 foreach($dll in Get-ChildItem "$root\$dir\8.0.30\*.dll"){
 try{[void][Reflection.AssemblyName]::GetAssemblyName($dll.FullName)
 $refs[$dll.Name]=[Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($dll.FullName)}catch{}
 }}
$trees=foreach($file in Get-ChildItem *.cs){
 $src=[IO.File]::ReadAllText($file.FullName)
 $src=$src.Replace('ShowInTaskbar=false;', 'Title="Cliplet Prototype"; ShowInTaskbar=true;').Replace('Cliplet-6D544D15','Cliplet-Prototype-6D544D15').Replace('Options=simulation??Options.Load();','Options=simulation??new Options{Folder=AppContext.BaseDirectory, KeyCode=86};').Replace('Guard(()=>Startup(Options.Startup));','Archive.Put(new Content(Image:File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,@"..\docs\panel-preview.png")))); Archive.Put(new Content("Cliplet • Тест 742")); Archive.Put(new Content("Контроль 583")); Application.Current.Dispatcher.InvokeAsync(Toggle);')
 $src=$src.Replace('if(transferring) return;', 'Trace("transfer");if(transferring) return;').Replace('Clipboard.SetDataObject(data,true);','Trace("clipboard");Clipboard.SetDataObject(data,true);Trace("set");').Replace('catch(Exception) {Warn("Не удалось скопировать выбранное.");}', 'catch(Exception ex) {Trace(ex.ToString());}').Replace('public void Warn(string message)=>tray.ShowBalloonTip(3500,"Cliplet",message,Forms.ToolTipIcon.Warning);','static void Trace(string text)=>File.AppendAllText(Path.Combine(AppContext.BaseDirectory,"trace.txt"),text+Environment.NewLine); public void Warn(string message)=>Trace(message);').Replace('controller.Warn("Не удалось выполнить действие.");','controller.Warn(e.Exception.ToString());')
 [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($src,$null,$file.Name)
}
$options=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::WindowsApplication)
$c=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('Cliplet',[Microsoft.CodeAnalysis.SyntaxTree[]]$trees,[Microsoft.CodeAnalysis.MetadataReference[]]$refs.Values,$options)
$buffer=[IO.MemoryStream]::new()
$res=$c.Emit($buffer)
if(!$res.Success){$res.Diagnostics | Where-Object Severity -eq Error | ForEach-Object ToString;throw 'Build failed'}
$folder=Join-Path $PWD 'PROTOTYPE-paste'
[IO.Directory]::CreateDirectory($folder) | Out-Null
[IO.File]::WriteAllBytes("$folder\Cliplet.dll",$buffer.ToArray())
Copy-Item -LiteralPath 'app\Cliplet.exe','app\Cliplet.runtimeconfig.json' -Destination $folder

