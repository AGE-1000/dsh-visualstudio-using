# dsh-visualstudio-using — 兜底桥（无 csc 或 helper 编译失败时启用）
#
# 能力受限：只提供 hello / vs.capabilities / vs.status / metrics.sample，
# 其余操作一律返回 CAPABILITY_UNAVAILABLE，绝不假装成功。
# 协议与 VsBridge.exe 相同：一行一个 JSON 帧。

$ErrorActionPreference = 'SilentlyContinue'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8
$stdout = [Console]::Out

function Send-Frame($obj) {
  $json = $obj | ConvertTo-Json -Depth 12 -Compress
  $stdout.WriteLine($json)
  $stdout.Flush()
}

function Send-Ok($id, $data) {
  Send-Frame @{ id = $id; ok = $true; data = $data }
}

function Send-Err($id, $code, $message, $hint) {
  $err = @{ code = $code; message = $message }
  if ($hint) { $err.hint = $hint }
  Send-Frame @{ id = $id; ok = $false; error = $err }
}

function Get-RotInstances {
  $found = @()
  foreach ($v in @('18.0', '17.0', '16.0', '15.0', '14.0')) {
    try {
      $dte = [System.Runtime.InteropServices.Marshal]::GetActiveObject('VisualStudio.DTE.' + $v)
      if ($dte) {
        $found += @{ instanceId = ('VisualStudio.DTE.' + $v); progId = ('VisualStudio.DTE.' + $v); pid = 0; version = $v; ambiguous = $true }
      }
    } catch { }
  }
  return $found
}

while ($null -ne ($line = [Console]::In.ReadLine())) {
  if ([string]::IsNullOrWhiteSpace($line)) { continue }
  try { $frame = $line | ConvertFrom-Json } catch { Send-Err $null 'PROTOCOL_MISMATCH' '无法解析请求帧' $null; continue }
  $id = $frame.id
  $op = [string]$frame.op
  $args = $frame.args

  switch ($op) {
    'hello' {
      Send-Ok $id @{ protocol = 1; helperVersion = '0.1.0-fallback'; clr = $PSVersionTable.CLRVersion.ToString(); osVersion = [Environment]::OSVersion.VersionString; arch = 'x64'; elevated = $false; degraded = $true; pid = $PID }
    }
    'vs.capabilities' {
      $vswhere = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
      $vs = @{ installed = $false; instances = @(); latestDevenv = $null; vswhere = $null }
      if (Test-Path $vswhere) {
        $vs.vswhere = $vswhere
        try {
          $raw = & $vswhere -all -prerelease -products * -format json -utf8 2>$null | Out-String
          $parsed = $raw | ConvertFrom-Json
          $list = @()
          foreach ($p in $parsed) {
            $list += @{ installationPath = $p.installationPath; installationVersion = $p.installationVersion; displayName = $p.displayName; devenv = $p.productPath; piaPresent = $false }
          }
          $vs.instances = $list
          $vs.installed = ($list.Count -gt 0)
        } catch { }
      }
      Send-Ok $id @{
        helper = @{ version = '0.1.0-fallback'; protocol = 1; clr = $PSVersionTable.CLRVersion.ToString(); degraded = $true }
        os = @{ version = [Environment]::OSVersion.VersionString; arch = 'x64'; processorCount = [Environment]::ProcessorCount }
        elevation = @{ self = $false }
        vs = $vs
        perf = @{ os = $true; dotnetCounters = $false; dotnetTrace = $false; dotnet = @{ onPath = $false; globalTools = @() } }
      }
    }
    'vs.status' {
      $instances = Get-RotInstances
      Send-Ok $id @{ instances = $instances; count = $instances.Count; connected = $false }
    }
    'metrics.sample' {
      $pidValue = 0
      if ($args.pid) { $pidValue = [int]$args.pid }
      elseif ($args.processName) {
        $p = Get-Process -Name ([string]$args.processName) -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($p) { $pidValue = $p.Id }
      }
      if ($pidValue -le 0) { Send-Err $id 'PROCESS_NOT_FOUND' '找不到目标进程' '检查 pid 或 processName'; continue }
      $proc = Get-Process -Id $pidValue -ErrorAction SilentlyContinue
      if (-not $proc) { Send-Err $id 'PROCESS_NOT_FOUND' ('找不到 PID ' + $pidValue) $null; continue }
      $interval = 500
      if ($args.intervalMs) { $interval = [int]$args.intervalMs }
      $samples = 3
      if ($args.samples) { $samples = [int]$args.samples }
      $points = @()
      $peak = 0.0
      for ($i = 0; $i -lt $samples; $i++) {
        $proc.Refresh()
        $t0 = $proc.TotalProcessorTime
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        Start-Sleep -Milliseconds $interval
        $proc.Refresh()
        $t1 = $proc.TotalProcessorTime
        $elapsed = $sw.Elapsed.TotalMilliseconds
        $cpu = 0.0
        if ($elapsed -gt 0) { $cpu = (($t1 - $t0).TotalMilliseconds / $elapsed) / [Environment]::ProcessorCount * 100 }
        if ($cpu -lt 0) { $cpu = 0 }
        if ($cpu -gt $peak) { $peak = $cpu }
        $points += @{ cpuPercent = [math]::Round($cpu, 2); workingSetMB = [math]::Round($proc.WorkingSet64 / 1048576, 2); privateMB = [math]::Round($proc.PrivateMemorySize64 / 1048576, 2) }
      }
      Send-Ok $id @{ pid = $pidValue; processName = $proc.ProcessName; samples = $points; count = $points.Count; intervalMs = $interval; cpuPeak = [math]::Round($peak, 2); source = 'os-fallback' }
    }
    default {
      Send-Err $id 'CAPABILITY_UNAVAILABLE' ('兜底桥不支持 ' + $op) '安装 Visual Studio 并让 helper 编译成功，或使用 vs_capabilities / vs_metrics'
    }
  }
}
