param([string]$Cache="$PSScriptRoot\.cache")
$ErrorActionPreference="Stop"
Set-Location -LiteralPath $PSScriptRoot
$Cache=[IO.Path]::GetFullPath($Cache)
$target="Pearl-0.1.1-win-x64"
$out="$PSScriptRoot\dist"
$run="$out\$([guid]::NewGuid().ToString('N'))"
$stage="$run\app"
$test="$run\test"
New-Item -ItemType Directory -Force -Path $Cache,$stage,$test | Out-Null
function Get-PearlArchive($file,$url,$hash,$dest){
    $z=Join-Path $Cache $file
    if(!(Test-Path -LiteralPath $z) -or (Get-FileHash -LiteralPath $z).Hash -ne $hash){
        # SourceForge serves an HTML download page to browser-like user agents.
        $temp=Join-Path $run $file
        Invoke-WebRequest -UseBasicParsing -UserAgent 'PowerShell' -Uri $url -OutFile $temp
        if((Get-FileHash -LiteralPath $temp).Hash -ne $hash){throw "Checksum mismatch for $file"}
        Copy-Item -LiteralPath $temp -Destination $z -Force
    }
    Expand-Archive -LiteralPath $z -DestinationPath $dest
}
Get-PearlArchive 'python.zip' 'https://www.python.org/ftp/python/3.13.17/python-3.13.17-embed-amd64.zip' '9E35319BFFEDAB8B36AD44D8F377CB4F1733BCEC257A0B6D04D94F01486DDB38' "$stage\runtime"
Get-PearlArchive 'nsis.zip' 'https://downloads.sourceforge.net/project/nsis/NSIS%203/3.11/nsis-3.11.zip' 'C7D27F780DDB6CFFB4730138CD1591E841F4B7EDB155856901CDF5F214394FA1' "$run\tools"
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$flags=@('/nologo','/target:winexe','/platform:x64','/codepage:65001','/optimize+','/nowarn:0649,0169,0414','/win32icon:assets\Pearl.ico')
& "$fx\csc.exe" @flags "/lib:$fx\WPF" /reference:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Web.Extensions.dll "/out:$stage\Pearl.exe" src\Pearl.cs
if($LASTEXITCODE){throw 'WPF build failed'}
& "$fx\csc.exe" @flags "/out:$stage\DragonLink.exe" src\DragonLink.cs
if($LASTEXITCODE){throw 'DragonLink build failed'}
foreach($name in 'Pearl.xaml','Panel.xaml','Bubble.xaml','engine.py'){Copy-Item "src\$name" $stage}
Copy-Item 'assets\gpt-dragon-niang-extended.png','LICENSE','docs\使用说明.txt','docs\NOTICE.md' $stage
Copy-Item 'gpt-niang-usage\assets\*' $stage
foreach($file in 'Pearl.exe','Pearl.xaml','Panel.xaml','Bubble.xaml','gpt-dragon-niang-bust.png','gpt-dragon-niang-extended.png'){Copy-Item "$stage\$file" $test}
function Invoke-PearlTest($arg){
    $p=Start-Process "$test\Pearl.exe" -ArgumentList $arg -WorkingDirectory $test -WindowStyle Hidden -PassThru
    if(!$p.WaitForExit(30000)){throw 'WPF timeout'}
    if($p.ExitCode){Get-Content "$test\test-error.txt" -Encoding UTF8;throw "WPF failed $arg"}
}
Invoke-PearlTest '--preview'
Copy-Item "$test\preview.png" 'docs\preview.png'
& "$stage\runtime\python.exe" -I -B tests\test_engine.py
if($LASTEXITCODE){throw 'Engine tests failed'}
Invoke-PearlTest '--test'
Get-Content "$test\test-result.txt"
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip="$run\$target.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip)
Copy-Item $zip $out -Force
$deletes=Get-ChildItem $stage -File -Recurse | ForEach-Object {'Delete "$INSTDIR\'+$_.FullName.Substring($stage.Length+1)+'"'}
$deletes|Set-Content "$run\remove.nsh" -Encoding UTF8
$tool="$run\tools\nsis-3.11\makensis.exe"
& $tool /V2 /INPUTCHARSET UTF8 "/DROOT=$PSScriptRoot" "/DRUN=$run" "/DDEST=$out\$target-Setup.exe" build\setup.nsi
if($LASTEXITCODE){throw 'Installer build failed'}
Get-FileHash "$out\$target.zip","$out\$target-Setup.exe" |ForEach-Object {$_.Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($_.Path)}|Set-Content "$out\SHA256SUMS.txt" -Encoding ascii
Write-Output "$stage"
