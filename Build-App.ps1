<#
.SYNOPSIS
    Compiles Win11DeployStudio into a single portable 64-bit Windows WPF executable:
    D:\Downloads\win-setup\Win11DeployStudio.exe
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$root = if ($PSScriptRoot) { (Resolve-Path $PSScriptRoot).Path } else { (Get-Location).Path }
$srcDir = Join-Path $root "Win11DeployStudio"
$outExe = Join-Path $root "Win11DeployStudio.exe"
$fwDir  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc    = Join-Path $fwDir "csc.exe"

if (-not (Test-Path -LiteralPath $csc)) {
    throw "C# compiler not found at $csc"
}

$csFiles = Get-ChildItem -Path $srcDir -Filter "*.cs" -Recurse | ForEach-Object { "`"$($_.FullName)`"" }
$manifest = Join-Path $srcDir "app.manifest"
$iconPath = Join-Path $srcDir "app.ico"
$genIcon  = Join-Path $srcDir "Generate-Icon.ps1"

if (-not (Test-Path -LiteralPath $iconPath) -and (Test-Path -LiteralPath $genIcon)) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File $genIcon -OutIcoPath $iconPath
}

$refs = @(
    "$fwDir\WPF\PresentationFramework.dll",
    "$fwDir\WPF\PresentationCore.dll",
    "$fwDir\WPF\WindowsBase.dll",
    "$fwDir\System.Xaml.dll",
    "$fwDir\System.dll",
    "$fwDir\System.Core.dll",
    "$fwDir\System.Xml.dll",
    "$fwDir\System.Management.dll",
    "$fwDir\System.Web.Extensions.dll",
    "$fwDir\System.Windows.Forms.dll",
    "$fwDir\System.IO.Compression.dll",
    "$fwDir\System.IO.Compression.FileSystem.dll",
    "$fwDir\System.Drawing.dll"
) | ForEach-Object { "/reference:`"$_`"" }

$args = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/win32manifest:`"$manifest`"",
    "/win32icon:`"$iconPath`"",
    "/out:`"$outExe`""
) + $refs + $csFiles

Write-Host "Compiling portable Win11DeployStudio.exe..."
& $csc @args
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$item = Get-Item -LiteralPath $outExe
Write-Host "[OK] Built portable executable: $($item.FullName) ($([math]::Round($item.Length / 1KB, 1)) KB)"
