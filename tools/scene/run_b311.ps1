# 跑 B311 重建流程的一步；每步按退出码、预期产物和结束标记判断成败
# 用法：powershell -ExecutionPolicy Bypass -File run_b311.ps1 -Step <frames|sfm> [-Workers N] [-Mapper global|incremental] [-Force]
# frames：从原片抽帧到 data\b311\frames，检查，按 3DGS 的载入方式量内存；前后核对原片没被改动
# sfm：COLMAP 提特征、配对（同段相邻、画面相似、锚帧两两）、建模到 data\b311\colmap，检查注册情况；前后核对帧没被改动
# -Force：输出已存在时删掉重跑；-Mapper：建模用全局（默认）还是增量
param(
    [Parameter(Mandatory)][ValidateSet('frames', 'sfm')][string]$Step,
    [int]$Workers = 6,
    [ValidateSet('global', 'incremental')][string]$Mapper = 'global',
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
$ColmapDir = Join-Path $B311Root 'colmap'

$env:PYTHONUNBUFFERED = '1'

function Get-DirSnapshot {
    # 目录里文件的名字、大小、修改时间；一步的前后各取一次，必须一样
    param([Parameter(Mandatory)][string]$Path)
    $lines = Get-ChildItem -LiteralPath $Path -File | Sort-Object Name | ForEach-Object {
        "{0}`t{1}`t{2}" -f $_.Name, $_.Length, $_.LastWriteTimeUtc.Ticks
    }
    return ($lines -join "`n")
}

function Invoke-Colmap {
    # 跑一条 COLMAP 命令，完整输出另存到 logs\run_b311-<名字>.log
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string[]]$ArgumentList
    )
    Invoke-Native -FilePath $SceneColmapExe -ArgumentList $ArgumentList -LogPath (Join-Path $SceneLogsDir "run_b311-$Name.log")
}

function Invoke-ExtractFrames {
    Assert-Exists -Paths @($RawDir) -Hint '；原片目录不对，改 scene_env.ps1 或 b311.json'
    $before = Get-DirSnapshot -Path $RawDir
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
        $after = Get-DirSnapshot -Path $RawDir
        if ($after -ne $before) {
            throw "原片目录在抽帧前后不一样，见 $snapshotPath"
        }
        '原片前后一致'
    }
}

function Invoke-Sfm {
    Assert-Exists -Paths @($SceneColmapExe, $SceneVocabTree) -Hint '；先运行 setup_colmap.ps1'
    Assert-Exists -Paths @((Join-Path $FramesDir 'frames.csv')) -Hint '；先跑 -Step frames'
    $before = Get-DirSnapshot -Path $FramesDir
    $dir = New-StepOutput -Path $ColmapDir -Root $B311Root -Force:$Force
    $database = Join-Path $dir 'database.db'
    $sparse = Join-Path $dir 'sparse'
    $colmap = $B311.colmap

    Invoke-SceneStep -Script $ScriptName -Step 'sfm-lists' -Action {
        # 帧目录里还有 csv、json，提特征只给 JPEG 的名单；锚帧两两成对，交给 matches_importer
        $rows = @(Import-Csv -LiteralPath (Join-Path $FramesDir 'frames.csv') -Encoding UTF8)
        $utf8 = New-Object Text.UTF8Encoding $false
        [IO.File]::WriteAllLines((Join-Path $dir 'image_list.txt'), [string[]]@($rows | ForEach-Object { $_.file }), $utf8)
        $anchors = @($rows | Where-Object { $_.kind -ne 'window' } | ForEach-Object { $_.file })
        $pairs = New-Object Collections.Generic.List[string]
        for ($i = 0; $i -lt $anchors.Count; $i++) {
            for ($j = $i + 1; $j -lt $anchors.Count; $j++) {
                $pairs.Add($anchors[$i] + ' ' + $anchors[$j])
            }
        }
        [IO.File]::WriteAllLines((Join-Path $dir 'anchor_pairs.txt'), $pairs.ToArray(), $utf8)
        '{0} 张帧，{1} 张锚帧，{2} 对' -f $rows.Count, $anchors.Count, $pairs.Count
    }

    # 全部帧共用一个相机；初值取阶段 1 试跑估出的两个焦距的平均，主点在中心，畸变从 0 开始
    $params = '{0},{0},1920,1080,0,0,0,0' -f $colmap.initial_focal
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-features' -Action {
        Invoke-Colmap -Name 'sfm-features' -ArgumentList @(
            'feature_extractor', '--database_path', $database, '--image_path', $FramesDir,
            '--image_list_path', (Join-Path $dir 'image_list.txt'),
            '--ImageReader.camera_model', $colmap.camera_model, '--ImageReader.single_camera', '1',
            '--ImageReader.camera_params', $params, '--FeatureExtraction.use_gpu', '1')
    }
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-sequential' -Action {
        Invoke-Colmap -Name 'sfm-sequential' -ArgumentList @(
            'sequential_matcher', '--database_path', $database,
            '--SequentialMatching.overlap', "$($colmap.sequential_overlap)", '--FeatureMatching.use_gpu', '1')
    }
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-vocab-tree' -Action {
        Invoke-Colmap -Name 'sfm-vocab-tree' -ArgumentList @(
            'vocab_tree_matcher', '--database_path', $database, '--VocabTreeMatching.vocab_tree_path', $SceneVocabTree,
            '--VocabTreeMatching.num_images', "$($colmap.vocab_tree_images)", '--FeatureMatching.use_gpu', '1')
    }
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-anchor-pairs' -Action {
        Invoke-Colmap -Name 'sfm-anchor-pairs' -ArgumentList @(
            'matches_importer', '--database_path', $database, '--match_list_path', (Join-Path $dir 'anchor_pairs.txt'),
            '--match_type', 'pairs', '--FeatureMatching.use_gpu', '1')
    }
    Invoke-SceneStep -Script $ScriptName -Step "sfm-mapper-$Mapper" -Action {
        New-Item -ItemType Directory -Path $sparse | Out-Null
        $command = if ($Mapper -eq 'global') { 'global_mapper' } else { 'mapper' }
        Invoke-Colmap -Name "sfm-mapper-$Mapper" -ArgumentList @(
            $command, '--database_path', $database, '--image_path', $FramesDir, '--output_path', $sparse)
        (@(Get-ChildItem -LiteralPath $sparse -Directory) | ForEach-Object { $_.Name }) -join ','
    }
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-check' -Action {
        # 每个模型都转成文本，检查挑注册最多的那个
        $text = Join-Path $dir 'text'
        New-Item -ItemType Directory -Path $text | Out-Null
        foreach ($model in @(Get-ChildItem -LiteralPath $sparse -Directory)) {
            $out = Join-Path $text $model.Name
            New-Item -ItemType Directory -Path $out | Out-Null
            Invoke-Native -FilePath $SceneColmapExe -ArgumentList @(
                'model_converter', '--input_path', $model.FullName, '--output_path', $out, '--output_type', 'TXT')
        }
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'sfm', '--config', $Config, '--frames-dir', $FramesDir, '--colmap-dir', $dir)
        if ((Get-DirSnapshot -Path $FramesDir) -ne $before) {
            throw '帧目录在建模前后不一样'
        }
        (Get-Content -LiteralPath (Join-Path $dir 'sfm_check.json') -Raw -Encoding UTF8 | ConvertFrom-Json).summary
    }
}

switch ($Step) {
    'frames' { Invoke-ExtractFrames }
    'sfm' { Invoke-Sfm }
}

'RUN_B311_{0}_DONE' -f $Step.ToUpper()
