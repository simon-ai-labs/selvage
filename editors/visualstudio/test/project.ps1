<#
  Makes the project that run.ps1 needs: the method Outstanding of the quickstart with the packages of a directory, built once with the real prover.
  It also unpacks the tool of these packages.

    pwsh -File project.ps1 -Packages artifacts\release -Tool C:\tool -Project C:\Delivery
#>
param([Parameter(Mandatory)][string]$Packages, [Parameter(Mandatory)][string]$Tool, [Parameter(Mandatory)][string]$Project)
$ErrorActionPreference = 'Stop'
$files = (Resolve-Path $Packages).Path
$package = Get-ChildItem $files -Filter 'Selvage.*.nupkg' | Where-Object Name -match '^Selvage\.\d'
$version = $package.Name -replace '^Selvage\.(\d.*)\.nupkg$', '$1'
Expand-Archive $package.FullName $Tool
New-Item -ItemType Directory $Project | Out-Null
Set-Location $Project
Set-Content nuget.config "<configuration><packageSources><clear /><add key=`"files`" value=`"$files`" /><add key=`"nuget.org`" value=`"https://api.nuget.org/v3/index.json`" /></packageSources></configuration>"
Set-Content Delivery.csproj "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><TargetFramework>net11.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup><ItemGroup><PackageReference Include=`"Selvage.Build`" Version=`"$version`" /></ItemGroup></Project>"
Set-Content Code.cs @'
using Selvage;

namespace Delivery;

public static class Amounts
{
    [Verify]
    public static long Outstanding(long total, long paid)
    {
        Spec.Requires(total >= 0L && paid >= 0L);
        Spec.Ensures((long result) => result >= 0L);
        return total > paid ? checked(total - paid) : 0L;
    }
}
'@
dotnet build
if ($LASTEXITCODE -ne 0) { exit 1 }
