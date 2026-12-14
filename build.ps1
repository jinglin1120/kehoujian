param([string]$OutDir = (Join-Path $PSScriptRoot "bin"), [switch]$TestBuild)
$ErrorActionPreference="Stop"
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if(!(Test-Path -LiteralPath "$framework\csc.exe")) { $framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir=(Resolve-Path -LiteralPath $OutDir).Path
Push-Location -LiteralPath $PSScriptRoot
try {
    $refs=@("System.Xaml.dll","System.Web.Extensions.dll","$framework\WPF\WindowsBase.dll","$framework\WPF\PresentationCore.dll","$framework\WPF\PresentationFramework.dll")
    $refs+=@("System.Runtime.dll","System.Runtime.InteropServices.dll","System.Runtime.Extensions.dll","System.Windows.Forms.dll","System.Drawing.dll")
    foreach($name in @('Foundation','Media','Graphics','Globalization','Storage')) {
        $refs+="$env:WINDIR\System32\WinMetadata\Windows.$name.winmd"
    }
    $opts=@("/nologo","/platform:anycpu","/codepage:65001","/optimize+","/win32icon:book.ico")
    $opts+=$refs | ForEach-Object {"/reference:$_"}
    $opts+=@("/resource:schedule.json,schedule.json","/resource:Main.xaml,Main.xaml","/resource:Report.html,Report.html","/resource:Scan.xaml,Scan.xaml")
    if($TestBuild) {
        $opts+=@("/target:exe","/main:ClassLog.Test","/out:$OutDir\test.exe","Test.cs")
    } else {
        $opts+=@("/target:winexe","/out:$OutDir\课后笺.exe")
    }
    & "$framework\csc.exe" @opts App.cs Data.cs Today.cs Recognition.cs Suggestions.cs Scan.cs Board.cs Reminders.cs
    if($LASTEXITCODE -ne 0){throw "C# build failed."}
    if(!(Test-Path -LiteralPath "$OutDir\课表.json")){
        Copy-Item -LiteralPath ".\schedule.json" -Destination "$OutDir\课表.json"
    }
} finally {Pop-Location}
