<#
.SYNOPSIS
    Fork tool (not part of upstream Playnite): builds this checkout in Release mode and installs it
    over the installed Playnite program folder, keeping files that only the official installer provides.

.DESCRIPTION
    Library data (%APPDATA%\Playnite) is never touched. Only the program folder is replaced:

    1. Builds the full app (desktop, fullscreen, browser process, SDK, toolbox) into build\Release.
    2. Closes running Playnite from the install folder through its own --shutdown command.
    3. Renames the install folder:
         - first run:  <InstallDir>-official   (your original official install, kept for rollback)
         - later runs: <InstallDir>-previous   (the build you had before, replaced each run)
    4. Copies the new build into the install folder, then copies in anything from the renamed folder
       that the new build does not have (uninstaller, built-in library extensions, extra built-in
       themes, VC++ runtime DLLs, shortcuts). Files from the new build always win.
    5. Starts Playnite.

    Rollback to the official version: close Playnite, delete <InstallDir> and rename
    <InstallDir>-official back to <InstallDir>.

    After merging upstream changes (git pull upstream master), just run this script again.

.EXAMPLE
    .\install-local.ps1
.EXAMPLE
    .\install-local.ps1 -SkipBuild    # reinstall the last build without rebuilding
#>
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA "Playnite"),
    [string]$OutputDir = (Join-Path $PSScriptRoot "Release"),
    [switch]$SkipBuild,
    [switch]$SkipInstall,
    [switch]$NoStart
)

$ErrorActionPreference = "Stop"
$sourceDir = (Resolve-Path (Join-Path $PSScriptRoot "..\source")).Path
$InstallDir = $InstallDir.TrimEnd('\')
$OutputDir = $OutputDir.TrimEnd('\')

function Write-Step([string]$text)
{
    Write-Host "==> $text" -ForegroundColor Cyan
}

function Find-MSBuild
{
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere)
    {
        $path = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
        if ($path -and (Test-Path $path))
        {
            return $path
        }
    }

    throw "MSBuild not found. Install Visual Studio or the Visual Studio Build Tools."
}

function Remove-AppConfigRedirect([string]$configFile)
{
    # Same fix as upstream build.ps1: the compiler generates a wrong binding redirect
    # for System.Runtime.InteropServices.RuntimeInformation.
    if (!(Test-Path $configFile))
    {
        return
    }

    $xml = [xml](Get-Content $configFile -Raw)
    $node = $xml.configuration.runtime.assemblyBinding | Where-Object {
        $_.dependentAssembly.assemblyIdentity.name -eq "System.Runtime.InteropServices.RuntimeInformation"
    }

    if ($node)
    {
        $xml.configuration.runtime.RemoveChild($node) | Out-Null
        $xml.Save($configFile)
    }
}

function Invoke-Robocopy([string]$from, [string]$to, [string[]]$extraArgs)
{
    & robocopy $from $to /E /NFL /NDL /NJH /NJS /NP @extraArgs | Out-Null
    # Robocopy exit codes below 8 mean success.
    if ($LASTEXITCODE -ge 8)
    {
        throw "robocopy failed ($LASTEXITCODE) copying $from to $to"
    }

    $global:LASTEXITCODE = 0
}

# -------------------------------------------
#                 Build
# -------------------------------------------
if (!$SkipBuild)
{
    $msbuild = Find-MSBuild
    Write-Step "Building Release with $msbuild"

    if (Test-Path $OutputDir)
    {
        Remove-Item $OutputDir -Recurse -Force
    }

    # NuGetAudit is off because Release treats warnings as errors and upstream depends on packages
    # with published advisories (LiteDB, Newtonsoft.Json, AngleSharp). PostBuildEvent is cleared because
    # upstream's "SETX PLAYNITE_SLN" step breaks on paths containing spaces.
    & dotnet restore (Join-Path $sourceDir "Playnite.slnx") -p:NuGetAudit=false -v:quiet
    if ($LASTEXITCODE -ne 0)
    {
        throw "Restore failed."
    }

    & $msbuild (Join-Path $PSScriptRoot "build.xml") `
        "/p:SolutionDir=$sourceDir/" `
        "/p:OutputPath=$OutputDir/" `
        "/p:Configuration=Release" `
        "/p:Platform=x86" `
        "/p:NuGetAudit=false" `
        "/p:PostBuildEvent=" `
        "/t:Build" "/m" "/v:minimal" "/nologo"
    if ($LASTEXITCODE -ne 0)
    {
        throw "Build failed."
    }

    # Same cleanup as upstream build.ps1.
    @(
        "System.Management.Automation.dll",
        "Windows.winmd",
        "CefSharp.BrowserSubprocess.exe",
        "CefSharp.BrowserSubprocess.pdb",
        "CefSharp.BrowserSubprocess.Core.pdb",
        "CefSharp.Core.Runtime.pdb"
    ) | ForEach-Object { Remove-Item (Join-Path $OutputDir $_) -ErrorAction SilentlyContinue }

    Remove-AppConfigRedirect (Join-Path $OutputDir "Playnite.DesktopApp.exe.config")
    Remove-AppConfigRedirect (Join-Path $OutputDir "Playnite.FullscreenApp.exe.config")

    if (!(Test-Path (Join-Path $OutputDir "Playnite.DesktopApp.exe")))
    {
        throw "Build output is missing Playnite.DesktopApp.exe in $OutputDir"
    }

    Write-Step "Build output: $OutputDir"
}

if ($SkipInstall)
{
    return
}

# -------------------------------------------
#                 Install
# -------------------------------------------
if (!(Test-Path (Join-Path $OutputDir "Playnite.DesktopApp.exe")))
{
    throw "No build found in $OutputDir. Run without -SkipBuild first."
}

if (!(Test-Path $InstallDir))
{
    throw "Install folder $InstallDir not found."
}

function Get-InstallProcesses
{
    Get-Process Playnite.DesktopApp, Playnite.FullscreenApp, Playnite.BrowserProcess, CefSharp.BrowserSubprocess -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -and $_.Path.StartsWith($InstallDir + '\', [StringComparison]::OrdinalIgnoreCase) }
}

$running = Get-InstallProcesses | Where-Object { $_.ProcessName -like "Playnite.*App" }
if ($running)
{
    Write-Step "Closing Playnite"
    & (Join-Path $InstallDir "Playnite.DesktopApp.exe") --shutdown
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-InstallProcesses | Where-Object { $_.ProcessName -like "Playnite.*App" }) -and (Get-Date) -lt $deadline)
    {
        Start-Sleep -Milliseconds 500
    }

    if (Get-InstallProcesses | Where-Object { $_.ProcessName -like "Playnite.*App" })
    {
        throw "Playnite did not close within 60 seconds. Close it manually and run again."
    }
}

# Leftover browser helper processes exit on their own shortly after Playnite does.
$deadline = (Get-Date).AddSeconds(15)
while ((Get-InstallProcesses) -and (Get-Date) -lt $deadline)
{
    Start-Sleep -Milliseconds 500
}
Get-InstallProcesses | Stop-Process -Force -ErrorAction SilentlyContinue

$officialDir = "$InstallDir-official"
$previousDir = "$InstallDir-previous"
if (!(Test-Path $officialDir))
{
    $oldDir = $officialDir
}
else
{
    $oldDir = $previousDir
    if (Test-Path $previousDir)
    {
        Write-Step "Removing older backup $previousDir"
        Remove-Item $previousDir -Recurse -Force
    }
}

Write-Step "Moving current install to $oldDir"
try
{
    Move-Item $InstallDir $oldDir
}
catch
{
    throw "Could not rename $InstallDir (a file in it is probably open, e.g. in Explorer). Close it and run again. $_"
}

try
{
    Write-Step "Installing new build to $InstallDir"
    Invoke-Robocopy $OutputDir $InstallDir @()

    Write-Step "Keeping installer-only files from $oldDir"
    # /XC /XN /XO: skip files that exist in both places, so only files missing from the new build are copied.
    Invoke-Robocopy $oldDir $InstallDir @("/XC", "/XN", "/XO")
}
catch
{
    Write-Warning "Install failed, restoring previous install. $_"
    if (Test-Path $InstallDir)
    {
        Remove-Item $InstallDir -Recurse -Force
    }

    Move-Item $oldDir $InstallDir
    throw
}

if (!(Test-Path (Join-Path $InstallDir "unins000.exe")))
{
    Write-Warning "unins000.exe is missing from $InstallDir. Playnite will run in portable mode and look for its library next to the exe."
}

Write-Step "Done. Official install kept in $officialDir"
if (!$NoStart)
{
    Start-Process (Join-Path $InstallDir "Playnite.DesktopApp.exe") -WorkingDirectory $InstallDir
}
