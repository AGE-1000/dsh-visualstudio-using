param(
  [string]$Out = ''
)

$ErrorActionPreference = 'Stop'
$helperDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Out)) {
  $Out = Join-Path $helperDir 'bin\VsBridge.exe'
}

$pf = [Environment]::GetFolderPath('ProgramFiles')
$pf86 = [Environment]::GetFolderPath('ProgramFilesX86')

function Find-VsInstall {
  $vswhere = Join-Path $pf86 'Microsoft Visual Studio\Installer\vswhere.exe'
  if (Test-Path $vswhere) {
    $paths = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.CoreEditor -property installationPath 2>$null
    foreach ($p in $paths) { if ($p) { return $p.Trim() } }
    $all = & $vswhere -all -prerelease -products * -property installationPath 2>$null
    foreach ($p in $all) { if ($p) { return $p.Trim() } }
  }
  $sx = 'HKLM:\SOFTWARE\Microsoft\VisualStudio\SxS\VS7'
  if (Test-Path $sx) {
    $props = Get-ItemProperty $sx
    foreach ($name in ($props.PSObject.Properties.Name | Sort-Object -Descending)) {
      if ($name -match '^\d+\.0$') { return $props.$name }
    }
  }
  return $null
}

$vsRoot = Find-VsInstall
$pia = $null
if ($vsRoot) {
  $candidate = Join-Path $vsRoot 'Common7\IDE\PublicAssemblies'
  if (Test-Path (Join-Path $candidate 'envdte.dll')) { $pia = $candidate }
}
if (-not $pia) {
  foreach ($v in @('2022\Preview','2022\Community','2022\Professional','2022\Enterprise','2019\Community','2019\Professional','2019\Enterprise')) {
    $p = Join-Path $pf ('Microsoft Visual Studio\' + $v + '\Common7\IDE\PublicAssemblies')
    if (Test-Path (Join-Path $p 'envdte.dll')) { $pia = $p; break }
  }
}
if (-not $pia) {
  Write-Output 'BUILD_FAILED: 找不到 EnvDTE 互操作程序集（Common7\IDE\PublicAssemblies），请确认已安装 Visual Studio'
  exit 2
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
  $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
  Write-Output 'BUILD_FAILED: 找不到 csc.exe（.NET Framework 4.x 编译器）'
  exit 3
}

$outDir = Split-Path -Parent $Out
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir -Force | Out-Null }

$sources = @(Get-ChildItem (Join-Path $helperDir 'VsBridge\*.cs') | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) {
  Write-Output 'BUILD_FAILED: helper\VsBridge 下没有 .cs 源文件'
  exit 4
}

$refs = @(
  ('/r:' + (Join-Path $pia 'envdte.dll')),
  ('/r:' + (Join-Path $pia 'envdte80.dll')),
  '/r:System.Windows.Forms.dll',
  '/r:System.Core.dll'
)
# VS2022 起 envdte.dll 是转发程序集，真实类型在 Microsoft.VisualStudio.Interop.dll
$interop = Join-Path $pia 'Microsoft.VisualStudio.Interop.dll'
if (Test-Path $interop) { $refs += ('/r:' + $interop) }

$cscArgs = @('/nologo', '/target:exe', '/platform:x64', '/optimize+', ('/out:' + $Out)) + $refs + $sources

if (Test-Path $Out) { Remove-Item $Out -Force -ErrorAction SilentlyContinue }

& $csc @cscArgs 2>&1 | ForEach-Object { Write-Output $_ }
$code = $LASTEXITCODE
if ($code -ne 0 -or -not (Test-Path $Out)) {
  Write-Output ('BUILD_FAILED: csc 退出码 ' + $code + '，见上方编译输出')
  exit 5
}

# 运行期需要：envdte 转发程序集 + 真实类型所在的 Interop 程序集，必须与 exe 同目录
$runtimeDeps = @('envdte.dll', 'envdte80.dll', 'Microsoft.VisualStudio.Interop.dll')
foreach ($dep in $runtimeDeps) {
  $src = Join-Path $pia $dep
  if (Test-Path $src) { Copy-Item $src (Join-Path $outDir $dep) -Force }
}

Write-Output ('BUILD_OK ' + $Out)
exit 0
