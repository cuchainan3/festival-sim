# 跑 B311 重建流程的一步；每步按退出码、预期产物和结束标记判断成败
# 用法：powershell -ExecutionPolicy Bypass -File run_b311.ps1 -Step <frames> [-Workers N] [-Force]
# frames：从原片抽帧到 data\b311\frames，检查，按 3DGS 的载入方式量内存；前后核对原片没被改动
# -Force：输出已存在时删掉重跑
param(
    [Parameter(Mandatory)][ValidateSet('frames')][string]$Step,
    [int]$Workers = 6,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\scene_env.ps1"
$ScriptName = 'run_b311'
Initialize-SceneDirs

$Config = Join-Path $PSScriptRoot 'b311.json'
$B311 = Get-Content -LiteralPath $Config -Raw -Encoding UTF8 | ConvertFrom-Json
$RawDir = Join-Path $SceneB311RawRoot $B311.raw_subdir
$B311Root = Join-Path $SceneDataRoot 'data\b311'
$FramesDir = Join-Path $B311Root 'frames'
$GsDir = Join-Path $SceneWorkDir 'gaussian-splatting'

$env:PYTHONUNBUFFERED = '1'

function Get-RawSnapshot {
    # 原片目录的文件名、大小、修改时间；抽帧前后各取一次，必须一样
    $lines = Get-ChildItem -LiteralPath $RawDir -File | Sort-Object Name | ForEach-Object {
        "{0}`t{1}`t{2}" -f $_.Name, $_.Length, $_.LastWriteTimeUtc.Ticks
    }
    return ($lines -join "`n")
}

function Invoke-ExtractFrames {
    Assert-Exists -Paths @($RawDir) -Hint '；原片目录不对，改 scene_env.ps1 或 b311.json'
    $before = Get-RawSnapshot
    $snapshotPath = Join-Path $SceneLogsDir 'b311-raw-snapshot.txt'
    [IO.File]::WriteAllText($snapshotPath, $before + "`n", (New-Object Text.UTF8Encoding $false))
    if (-not (Test-Path -LiteralPath $B311Root)) {
        New-Item -ItemType Directory -Path $B311Root | Out-Null
    }

    Invoke-SceneStep -Script $ScriptName -Step 'extract-frames' -Action {
        $dir = New-StepOutput -Path $FramesDir -Root $B311Root -Force:$Force
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir 'run_b311-frames.log') -ArgumentList @(
            (Join-Path $PSScriptRoot 'extract_frames.py'), 'extract', '--config', $Config, '--raw-dir', $RawDir,
            '--out-dir', $dir, '--workers', "$Workers")
        $dir
    }

    Invoke-SceneStep -Script $ScriptName -Step 'measure-load' -Action {
        $sample = New-StepOutput -Path (Join-Path $B311Root 'load_sample') -Root $B311Root -Replace
        Invoke-Python -WorkDir $GsDir -LogPath (Join-Path $SceneLogsDir 'run_b311-load.log') -ArgumentList @(
            (Join-Path $PSScriptRoot 'extract_frames.py'), 'measure-load', '--config', $Config, '--frames-dir', $FramesDir,
            '--sample-dir', $sample, '--gs-dir', $GsDir)
        Remove-Item -LiteralPath $sample -Recurse -Force
        (Get-Content -LiteralPath (Join-Path $FramesDir 'load_measure.json') -Raw -Encoding UTF8 | ConvertFrom-Json).per_frame_mb
    }

    Invoke-SceneStep -Script $ScriptName -Step 'check-frames' -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'frames', '--config', $Config, '--frames-dir', $FramesDir, '--load')
        $after = Get-RawSnapshot
        if ($after -ne $before) {
            throw "原片目录在抽帧前后不一样，见 $snapshotPath"
        }
        '原片前后一致'
    }
}

switch ($Step) {
    'frames' { Invoke-ExtractFrames }
}

'RUN_B311_{0}_DONE' -f $Step.ToUpper()
