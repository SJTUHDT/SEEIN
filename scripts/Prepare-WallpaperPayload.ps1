[CmdletBinding()]
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$project=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
. (Join-Path $PSScriptRoot 'BuildEnvironment.ps1')
$dotnet=Get-SeeinDotnet
$env:PATH=(Split-Path (Get-Command node.exe).Source)+';'+$env:PATH
$ui=Join-Path $project 'tools/wallpaper-preview/ui'
Push-Location $ui
try {
 & npm.cmd ci --no-audit --no-fund
 if($LASTEXITCODE){throw 'Wallpaper UI dependency restore failed.'}
 & npx.cmd vite build
 if($LASTEXITCODE){throw 'Wallpaper UI build failed.'}
} finally {Pop-Location}
$hostRoot=Join-Path $Destination 'host'
& $dotnet publish (Join-Path $project 'src/Modules/Wallpaper/Host/Seein.WallpaperHost.csproj') -c Release -r win-x64 --self-contained true -o $hostRoot -v:q
if($LASTEXITCODE){throw 'Wallpaper host build failed.'}
# Run from a VS x64 developer PowerShell with Windows SDK tools on PATH.
& cl.exe /nologo /LD /O2 /MT /EHsc /std:c++17 /utf-8 (Join-Path $project 'tools/wallpaper-preview/native/tray_bridge.cpp') /link user32.lib ("/OUT:"+(Join-Path $hostRoot 'seetraybridge.dll'))
if($LASTEXITCODE){throw 'Native tray bridge build failed.'}
& fxc.exe /nologo /T ps_2_0 /E main /O3 /Fo (Join-Path $hostRoot 'seewall-color.ps') (Join-Path $project 'tools/wallpaper-preview/native/color_adjust.hlsl')
if($LASTEXITCODE){throw 'Color shader build failed.'}
New-Item -ItemType Directory -Path (Join-Path $Destination 'web'),(Join-Path $Destination 'licenses') -Force | Out-Null
Copy-Item -Path (Join-Path $ui 'dist/*') -Destination (Join-Path $Destination 'web') -Recurse -Force
foreach($name in 'react','react-dom'){Copy-Item -LiteralPath (Join-Path $ui ('node_modules/'+$name+'/LICENSE')) -Destination (Join-Path $Destination ('licenses/'+$name+'.LICENSE')) -Force}
Copy-Item -LiteralPath (Join-Path $project 'tools/wallpaper-preview/Fluent-icons.LICENSE') -Destination (Join-Path $Destination 'licenses') -Force
foreach($name in 'LICENSE.txt','NOTICE.txt'){Copy-Item -LiteralPath (Join-Path $env:USERPROFILE ('.nuget/packages/microsoft.web.webview2/1.0.4314.35/'+$name)) -Destination (Join-Path $Destination ('licenses/WebView2.'+$name)) -Force}
Get-ChildItem -LiteralPath $hostRoot -File -Filter '*.pdb' | Remove-Item
