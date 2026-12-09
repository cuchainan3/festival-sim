# 装 COLMAP：下载钉住版本的 Windows CUDA 版和默认的词汇树，核对 SHA256，解压到数据目录的 tools\ 下
# 用法：powershell -ExecutionPolicy Bypass -File setup_colmap.ps1 [-Force] [-Probe]
# -Force：安装目录已存在时删掉重装（下载缓存核对过哈希的照旧用）
# -Probe：装好后用 b311.json 指定那一段的前几张抽出的帧，走一遍提特征、配对、建模、转文本、变换、去畸变，
#         GPU 不行的步骤退回 CPU；结果写 logs\colmap_probe.json。要先跑 run_b311.ps1 -Step frames
# 下载用 curl.exe，它认 HTTPS_PROXY 环境变量
param(
    [switch]$Force,
    [switch]$Probe
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\scene_env.ps1"
$ScriptName = 'setup_colmap'
Initialize-SceneDirs

$ZipPath = Join-Path $SceneCacheDir ('colmap-{0}-x64-windows-cuda.zip' -f $SceneColmap.Version)

function Get-VerifiedDownload {
    # 缓存里有且哈希对就直接用；否则下载到临时文件，哈希对了才改名，不对就删掉并抛出
    param(
        [Parameter(Mandatory)][string]$Url,
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Sha256
    )
    if (Test-Path -LiteralPath $Path) {
        if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $Sha256) {
            return "缓存里已有，哈希相符：$Path"
        }
        Remove-Item -LiteralPath $Path -Force
    }
    $partial = $Path + '.partial'
    Invoke-Native -FilePath 'curl.exe' -ArgumentList @('--location', '--fail', '--silent', '--show-error', '--retry', '3', '--output', $partial, $Url)
    $actual = (Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash
    if ($actual -ne $Sha256) {
        Remove-Item -LiteralPath $partial -Force
        throw "哈希不符：$Url 期望 $Sha256，实际 $actual"
    }
    Move-Item -LiteralPath $partial -Destination $Path
    return ('下载并核对：{0}（{1:N0} MB）' -f $Path, ((Get-Item -LiteralPath $Path).Length / 1MB))
}

function Install-Colmap {
    if (Test-Path -LiteralPath $SceneColmapDir) {
        if (-not $Force) {
            return "已安装：$SceneColmapDir（要重装加 -Force）"
        }
        Remove-Item -LiteralPath (Assert-UnderRoot -Path $SceneColmapDir -Root $SceneToolsDir) -Recurse -Force
    }
    # 先解到临时目录；4.2.1 的包顶层直接是 bin\、plugins\ 和两个 .bat，以后的版本若多包一层目录就取那一层
    $staging = New-StepOutput -Path (Join-Path $SceneToolsDir 'colmap-staging') -Root $SceneToolsDir -Replace
    Invoke-Native -FilePath 'tar.exe' -ArgumentList @('-xf', $ZipPath, '-C', $staging)
    $top = @(Get-ChildItem -LiteralPath $staging)
    if ($top.Count -eq 1 -and $top[0].PSIsContainer) {
        Move-Item -LiteralPath $top[0].FullName -Destination $SceneColmapDir
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
    else {
        Move-Item -LiteralPath $staging -Destination $SceneColmapDir
    }
    return ('解压到 {0}：{1}' -f $SceneColmapDir, ((Get-ChildItem -LiteralPath $SceneColmapDir | ForEach-Object { $_.Name }) -join ', '))
}

Invoke-SceneStep -Script $ScriptName -Step 'download-colmap' -Action {
    Get-VerifiedDownload -Url $SceneColmap.Url -Path $ZipPath -Sha256 $SceneColmap.Sha256
}
Invoke-SceneStep -Script $ScriptName -Step 'download-vocab-tree' -Action {
    Get-VerifiedDownload -Url $SceneColmap.VocabTreeUrl -Path $SceneVocabTree -Sha256 $SceneColmap.VocabTreeSha256
}
Invoke-SceneStep -Script $ScriptName -Step 'install-colmap' -Action { Install-Colmap }

Invoke-SceneStep -Script $ScriptName -Step 'check-colmap' -Action {
    Assert-Exists -Paths @($SceneColmapExe) -Hint '；包里的目录结构变了，改 scene_env.ps1 的 $SceneColmapExe'
    # help 的第一行形如 "COLMAP 4.2.1 -- Structure-from-Motion and Multi-View Stereo (Commit ... with CUDA)"
    $banner = (Get-NativeOutput -FilePath $SceneColmapExe -ArgumentList @('help') | Select-Object -First 1)
    if ($banner -notmatch ('^COLMAP ' + [regex]::Escape($SceneColmap.Version) + '\b')) {
        throw "版本不对：$banner"
    }
    $banner
}

if (-not $Probe) {
    'SETUP_COLMAP_DONE'
    return
}

# ---- 试跑 ----

$B311 = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'b311.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$B311Root = Join-Path $SceneDataRoot 'data\b311'
$FramesDir = Join-Path $B311Root 'frames'
$ProbeDir = New-StepOutput -Path (Join-Path $B311Root 'colmap_probe') -Root $B311Root -Replace
$ProbeImages = Join-Path $ProbeDir 'images'
$Database = Join-Path $ProbeDir 'database.db'
$ProbeLog = Join-Path $SceneLogsDir 'colmap_probe.json'
$Results = [ordered]@{ colmap = $SceneColmap.Version; segment = $B311.probe.segment; steps = [ordered]@{} }

function Invoke-ColmapProbeStep {
    # 跑一条 COLMAP 命令，记参数、用时、成败；GpuOption 给了时先用 GPU，失败再加上 GpuOption=0 重跑一次
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string[]]$ArgumentList,
        [string]$GpuOption = ''
    )
    $attempts = @()
    if ($GpuOption) {
        $attempts += , @($ArgumentList + @("--$GpuOption", '1'))
        $attempts += , @($ArgumentList + @("--$GpuOption", '0'))
    }
    else {
        $attempts += , $ArgumentList
    }
    foreach ($arguments in $attempts) {
        $log = Join-Path $ProbeDir ('{0}-{1}.log' -f $Name, $Results.steps.Count)
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $ok = $true
        $message = ''
        try {
            Invoke-Native -FilePath $SceneColmapExe -ArgumentList $arguments -LogPath $log
        }
        catch {
            $ok = $false
            $message = $_.Exception.Message
        }
        $watch.Stop()
        $key = if ($GpuOption) { '{0}-gpu{1}' -f $Name, $arguments[-1] } else { $Name }
        $Results.steps[$key] = [ordered]@{ ok = $ok; seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1); args = ($arguments -join ' '); log = $log; error = $message }
        if ($ok) {
            return
        }
    }
    throw "$Name 在 GPU 和 CPU 下都失败，见 $ProbeDir 下的日志"
}

try {
    Invoke-SceneStep -Script $ScriptName -Step 'probe-images' -Action {
        $rows = Import-Csv -LiteralPath (Join-Path $FramesDir 'frames.csv') -Encoding UTF8 | Where-Object { $_.segment -eq $B311.probe.segment }
        $picked = @($rows | Select-Object -First $B311.probe.frames)
        if ($picked.Count -lt $B311.probe.frames) {
            throw ('段 {0} 只有 {1} 张帧，要 {2} 张；先跑 run_b311.ps1 -Step frames' -f $B311.probe.segment, $picked.Count, $B311.probe.frames)
        }
        New-Item -ItemType Directory -Path $ProbeImages | Out-Null
        foreach ($row in $picked) {
            Copy-Item -LiteralPath (Join-Path $FramesDir $row.file) -Destination $ProbeImages
        }
        '{0} 张' -f $picked.Count
    }

    Invoke-SceneStep -Script $ScriptName -Step 'probe-colmap' -Action {
        Invoke-ColmapProbeStep -Name 'feature_extractor' -GpuOption 'FeatureExtraction.use_gpu' -ArgumentList @(
            'feature_extractor', '--database_path', $Database, '--image_path', $ProbeImages,
            '--ImageReader.camera_model', 'OPENCV', '--ImageReader.single_camera', '1')
        Invoke-ColmapProbeStep -Name 'sequential_matcher' -GpuOption 'FeatureMatching.use_gpu' -ArgumentList @(
            'sequential_matcher', '--database_path', $Database)
        $sparse = Join-Path $ProbeDir 'sparse'
        New-Item -ItemType Directory -Path $sparse | Out-Null
        Invoke-ColmapProbeStep -Name 'global_mapper' -ArgumentList @(
            'global_mapper', '--database_path', $Database, '--image_path', $ProbeImages, '--output_path', $sparse)

        # 建模的输出子目录（0、1……）各是一个模型；取第一个
        $model = Join-Path $sparse '0'
        Assert-Exists -Paths @($model)
        $Results.models = @(Get-ChildItem -LiteralPath $sparse -Directory | ForEach-Object { $_.Name })
        $text = Join-Path $ProbeDir 'text'
        New-Item -ItemType Directory -Path $text | Out-Null
        Invoke-ColmapProbeStep -Name 'model_converter' -ArgumentList @(
            'model_converter', '--input_path', $model, '--output_path', $text, '--output_type', 'TXT')

        # 变换文件是一行"比例 qw qx qy qz tx ty tz"；用比例 2、不转不移，转换后相机中心应当正好放大一倍
        $tform = Join-Path $ProbeDir 'scale2.txt'
        [IO.File]::WriteAllText($tform, "2 1 0 0 0 0 0 0`n", (New-Object Text.UTF8Encoding $false))
        $scaled = Join-Path $ProbeDir 'scaled'
        New-Item -ItemType Directory -Path $scaled | Out-Null
        Invoke-ColmapProbeStep -Name 'model_transformer' -ArgumentList @(
            'model_transformer', '--input_path', $model, '--output_path', $scaled, '--transform_path', $tform)
        $scaledText = Join-Path $ProbeDir 'scaled_text'
        New-Item -ItemType Directory -Path $scaledText | Out-Null
        Invoke-ColmapProbeStep -Name 'model_converter_scaled' -ArgumentList @(
            'model_converter', '--input_path', $scaled, '--output_path', $scaledText, '--output_type', 'TXT')

        $undistorted = Join-Path $ProbeDir 'undistorted'
        Invoke-ColmapProbeStep -Name 'image_undistorter' -ArgumentList @(
            'image_undistorter', '--image_path', $ProbeImages, '--input_path', $model, '--output_path', $undistorted,
            '--output_type', 'COLMAP')
        $Results.undistorted_layout = @(Get-ChildItem -LiteralPath $undistorted -Recurse -Depth 1 | ForEach-Object { $_.FullName.Substring($undistorted.Length + 1) })

        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'probe', '--probe-dir', $ProbeDir, '--scale', '2',
            '--output', (Join-Path $ProbeDir 'probe_check.json'))
        $Results.check = Get-Content -LiteralPath (Join-Path $ProbeDir 'probe_check.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        ($Results.steps.Keys -join ', ')
    }
}
finally {
    $json = $Results | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText($ProbeLog, $json, (New-Object Text.UTF8Encoding $false))
    Write-Host "试跑结果：$ProbeLog"
}

'SETUP_COLMAP_DONE'
