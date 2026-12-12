# 下载并解压 scrcpy（win64）到 ./scrcpy
# 用法: powershell -ExecutionPolicy Bypass -File .\setup.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $root 'scrcpy'
$ver  = 'v5.0.1'
$zip  = Join-Path $env:TEMP "scrcpy-win64-$ver.zip"

if (Test-Path (Join-Path $dest 'scrcpy.exe')) {
    Write-Host "scrcpy 已存在，跳过下载: $dest" -ForegroundColor Green
    exit 0
}

$asset = "scrcpy-win64-$ver.zip"
$direct = "https://github.com/Genymobile/scrcpy/releases/download/$ver/$asset"
$mirrors = @(
    $direct,
    "https://ghfast.top/$direct",
    "https://gh-proxy.com/$direct"
)

$ok = $false
foreach ($u in $mirrors) {
    Write-Host "下载: $u"
    try {
        if (Test-Path $zip) { Remove-Item $zip -Force }
        # 用 curl 更稳，失败再退回 Invoke-WebRequest
        $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
        if ($curl) {
            & curl.exe -L --connect-timeout 20 --max-time 600 --retry 2 -sS -o $zip $u
        } else {
            Invoke-WebRequest -Uri $u -OutFile $zip -UseBasicParsing -TimeoutSec 600
        }
        if ((Test-Path $zip) -and (Get-Item $zip).Length -gt 5MB) { $ok = $true; break }
    } catch {
        Write-Host "  失败: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

if (-not $ok) {
    Write-Error "下载失败。请手动下载 scrcpy $ver (win64) 解压到 $dest"
    exit 1
}

$tmp = Join-Path $env:TEMP "scrcpy-extract-$ver"
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
Expand-Archive -Path $zip -DestinationPath $tmp -Force

# 压缩包里可能套一层目录，统一摊平到 ./scrcpy
$inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
$src = if ($inner -and -not (Test-Path (Join-Path $tmp 'scrcpy.exe'))) { $inner.FullName } else { $tmp }
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Get-ChildItem $src -Force | Move-Item -Destination $dest -Force
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue

if (Test-Path (Join-Path $dest 'scrcpy.exe')) {
    Write-Host "完成: $dest" -ForegroundColor Green
    & (Join-Path $dest 'scrcpy.exe') --version | Select-Object -First 1
} else {
    Write-Error "解压后没找到 scrcpy.exe，请检查压缩包结构"
    exit 1
}
