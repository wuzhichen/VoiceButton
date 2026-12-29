param([switch]$Observer,[switch]$Test,[switch]$DesktopTest,[switch]$Isolated)
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$shared=[IO.Path]::GetFullPath((Join-Path $root '..\..\shared'))
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc=Join-Path $fx 'csc.exe'
$out=Join-Path $root 'build'
if ($Isolated) { $out=Join-Path $out 'isolated' }
[IO.Directory]::CreateDirectory($out) | Out-Null
$common=@('/nologo','/codepage:65001','/platform:x64','/optimize+','/warn:4','/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',"/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll","/r:$fx\WPF\WindowsBase.dll","/win32manifest:$root\app.manifest","/win32icon:$root\Assets\VoiceButton.ico")
function Compile([string]$file,[string]$main,[string]$target,[string[]]$sources){
  & $csc @common "/target:$target" "/main:VoiceButton.$main" "/out:$out\$file.exe" @sources
  if ($LASTEXITCODE -ne 0) { throw "Compiler failed: $file ($LASTEXITCODE)" }
  if ([IO.File]::Exists("$out\$file.exe.config")) { [IO.File]::Delete("$out\$file.exe.config") }
  Write-Host "Built $file.exe ($((Get-Item -LiteralPath "$out\$file.exe").Length) bytes)"
}
if ($Observer) {Compile 'VoiceButton.Observer' 'Observer' 'winexe' @("$root\App\Native.cs","$root\App\Diagnostics.cs","$root\App\Surfaces.cs","$root\Tests\Observer.cs");return}
$files=@([IO.Directory]::GetFiles("$root\App",'*.cs') | Sort-Object)
Compile 'VoiceButton' 'Program' 'winexe' $files
$common+='/define:OFFLINE_TEST'
if ($Test){
  $common+='/r:System.Web.Extensions.dll'
  Compile 'VoiceButton.Tests' 'Tests' 'exe' ($files+"$root\Tests\Tests.cs"+"$root\Tests\DoubleClick.cs")
  & "$out\VoiceButton.Tests.exe" "$shared\tests\GestureVectors.json" "$out"
  if($LASTEXITCODE -ne 0){throw 'Test suite failed'}
}
if ($DesktopTest){
  $common+='/define:DESKTOP_TEST'
  $desktop=$files+"$root\Tests\ControlWindow.cs"
  Compile 'VoiceButton.Lab' 'Lab' 'winexe' ($desktop+"$root\Tests\Lab.cs")
  $common+='/define:LOCAL_PIPELINE'
  Compile 'VoiceButton.Pipeline' 'Pipeline' 'winexe' ($desktop+"$root\Tests\Pipeline.cs"+"$root\Tests\ExternalEditor.cs")
}
