# 跑 B311 重建流程的一步；每步按退出码、预期产物和结束标记判断成败
# 用法：powershell -ExecutionPolicy Bypass -File run_b311.ps1 -Step <frames|sfm|refine|align|candidates|3dgs-all|prune|3dgs|review|ref|stylize|styled-review|merge> [-Workers N] [-Mapper global|incremental] [-ReuseMatches] [-Festival 节日] [-Iterations N] [-PaintingReviewed] [-Force]
# frames：从原片抽帧到 data\b311\frames，检查，按 3DGS 的载入方式量内存；前后核对原片没被改动
# sfm：COLMAP 提特征、配对（同段相邻、画面相似、锚帧两两）；筛掉配错的对（转了半圈的、和骨架模型对不上的）再建模到 data\b311\colmap，检查注册情况和倒着放的帧；前后核对帧没被改动
# refine：按轨迹去掉摆错位置的帧，去掉误差大的三维点、整体平差，再去掉三维点观测太少（位置约束不住）的帧，到 data\b311\colmap\refined，检查误差
# align：算到世界坐标的变换，套到模型上，去畸变到 data\b311\dataset，另存缩小一半的 images_2，检查对齐和 3DGS 读得进
# candidates：参考视角候选的打分和缩略图，到 data\refs\b311\candidates
# 3dgs-all：原版 3DGS 用全部帧（images_2）训练到 output\3dgs\b311_all，查训练日志和检查点（ReGS 读得进），前后核对数据集没被改动
# prune：用 b311_all 按每张帧自己的相机渲染、和原图比，PSNR 太低的（摆错位置的）从模型里去掉，到 data\b311\dataset_pruned（只有 sparse\0）
# 3dgs：用去掉摆错帧的模型再训练到 output\3dgs\b311（正式结果），检查同上，再给参与训练的帧逐帧打分、查平均 PSNR
# review：在记号上方眼高处渲染一圈环视图和总览，到 review\b311
# ref：按 b311.json 的 reference.frame 导出参考视角的原图、渲染图、相机参数、边缘叠图，到 data\refs\b311\view
# stylize：ReGS 按组员的参考图（data\refs\b311\<节日小写>\ 里唯一的一张 png 或 jpg）风格化日常版，到 output\regs\b311_<节日小写>；
#   参考视角（data\refs\b311\regs_ref）没有或和现在的检查点、分辨率对不上时先重建；参考图先按边缘对准照片（仿射），再查尺寸、平移和轮廓
# styled-review：风格化结果的环视图、环视相机下的深度、参考视角的渲染，到 review\b311_<节日小写>，查高斯数、参考视角和几何
# merge：两个参考视角各自的风格化结果按位置拼成一份（以记号为中心，水平方向离哪个参考视角的朝向近就取哪一份），
#   到 output\regs\b311_<节日小写>_merged，再像 styled-review 那样出环视图、按两个参考视角各查一次，到 review\b311_<节日小写>_merged
# -Festival：Christmas、Halloween、SpringFestival，试跑用 smoke；-Iterations：不是 b311.json 的值时算试跑，目录名后加 _it<N>
# 对照实验用：-DensifyUntil 改加密截止（目录名加 _du<N>）；-TrainDataset 换训练用的数据集（data\b311 下带 sparse\0 的目录，图片仍读 images_2）；-RunTag 给目录名加后缀
# -PaintingReviewed：参考图的轮廓和照片差得多、或某一块挪得超过上限，看过叠图、轮廓对得上时加
# -View 2：第二个参考视角（补第一张没看到的那一侧）：candidates 挑它的候选到 data\refs\b311\candidates2，ref 按 reference.frame2 导出到 data\refs\b311\view2；
#   stylize、styled-review 用第二张参考图（data\refs\b311\<节日小写>_2\）、ReGS 用的参考视角 data\refs\b311\regs_ref2，输出名在节日后加 _v2
# -Force：输出已存在时删掉重跑；-Mapper：建模用全局（默认）还是增量；-ReuseMatches：sfm 沿用已有的特征和配对，只重新筛对和建模
param(
    [Parameter(Mandatory)][ValidateSet('frames', 'sfm', 'refine', 'align', 'candidates', '3dgs-all', 'prune', '3dgs', 'review', 'ref', 'stylize', 'styled-review', 'merge')][string]$Step,
    [int]$Workers = 6,
    [ValidateSet('global', 'incremental')][string]$Mapper = 'global',
    [switch]$ReuseMatches,
    [ValidateSet('Christmas', 'Halloween', 'SpringFestival', 'smoke')][string]$Festival,
    [int]$Iterations = 0,
    [int]$DensifyUntil = 0,
    [string]$TrainDataset = '',
    [string]$RunTag = '',
    [ValidateSet('1', '2')][string]$View = '1',
    [switch]$PaintingReviewed,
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
$RefinedModel = Join-Path $ColmapDir 'refined'
$RefinedText = Join-Path $ColmapDir 'text_refined'
$DatasetDir = Join-Path $B311Root 'dataset'
$AlignmentDir = Join-Path $DatasetDir 'alignment'
$RefRoot = Join-Path $SceneDataRoot 'data\refs'
$OutputRoot = Join-Path $SceneDataRoot 'output'
$ModelAllDir = Join-Path $OutputRoot '3dgs\b311_all'
$ModelDir = Join-Path $OutputRoot '3dgs\b311'
$PruneDir = Join-Path $B311Root 'prune'
$PrunedDir = Join-Path $B311Root 'dataset_pruned'
$RegsDir = Join-Path $SceneWorkDir 'ReGS'
$ReviewRoot = Join-Path $SceneDataRoot 'review'
# 风格化（stylization 规划）：参考视角、组员的参考图、ReGS 的输出
$RefsB311 = Join-Path $RefRoot 'b311'
$StyledRoot = Join-Path $OutputRoot 'regs'
$DailyCheckpoint = Join-Path $ModelDir ('chkpnt{0}.pth' -f $B311.train.iterations)
$DailyPly = Join-Path $ModelDir ('point_cloud\iteration_{0}\point_cloud.ply' -f $B311.train.iterations)

# 输出被管道接走时 Python 会攒着不打、tqdm 会刷得太勤；这两项只影响输出
$env:PYTHONUNBUFFERED = '1'
$env:TQDM_MININTERVAL = '30'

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

function Invoke-FilterPairs {
    # 筛对的一步：filter_pairs.py 的子命令和参数；返回报告里的一句话
    param([Parameter(Mandatory)][string[]]$Arguments)
    $report = $Arguments[[Array]::IndexOf($Arguments, '--report') + 1]
    Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir "run_b311-pairs-$($Arguments[0]).log") -ArgumentList (
        @((Join-Path $PSScriptRoot 'filter_pairs.py'), $Arguments[0], '--config', $Config) + $Arguments[1..($Arguments.Count - 1)])
    (Get-Content -LiteralPath $report -Raw -Encoding UTF8 | ConvertFrom-Json).summary
}

function Invoke-Sfm {
    Assert-Exists -Paths @($SceneColmapExe, $SceneVocabTree) -Hint '；先运行 setup_colmap.ps1'
    Assert-Exists -Paths @((Join-Path $FramesDir 'frames.csv')) -Hint '；先跑 -Step frames'
    $before = Get-DirSnapshot -Path $FramesDir
    if ($ReuseMatches) {
        # 配对要二十多分钟，换建模方式时沿用；只删掉旧的筛对和建模结果
        $dir = $ColmapDir
        Assert-Exists -Paths @((Join-Path $dir 'database.db')) -Hint '；没有已有的配对，去掉 -ReuseMatches'
        foreach ($name in @('database_filtered.db', 'rotated_pairs.json', 'skeleton', 'database_gated.db', 'gated_pairs.json',
                'sparse', 'text')) {
            $old = Join-Path $dir $name
            if (Test-Path -LiteralPath $old) {
                Remove-Item -LiteralPath (Assert-UnderRoot -Path $old -Root $dir) -Recurse -Force
            }
        }
    }
    else {
        $dir = New-StepOutput -Path $ColmapDir -Root $B311Root -Force:$Force
    }
    $database = Join-Path $dir 'database.db'
    $filteredDatabase = Join-Path $dir 'database_filtered.db'
    $gatedDatabase = Join-Path $dir 'database_gated.db'
    $skeletonDir = Join-Path $dir 'skeleton'
    $sparse = Join-Path $dir 'sparse'
    $colmap = $B311.colmap

    if (-not $ReuseMatches) {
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
    }
    # 教室里成排的桌椅到处一样，画面相似配对会把不同地方的帧配在一起；分三步筛掉配错的对，每步都在数据库副本里删，原数据库不动
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-filter-rotated' -Action {
        # 云台拍的画面不会转半圈；内点特征方向差半圈的对删掉，留着会让一部分帧倒着进模型
        Invoke-FilterPairs -Arguments @('rotated', '--database', $database, '--output', $filteredDatabase,
            '--report', (Join-Path $dir 'rotated_pairs.json'))
    }
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-skeleton' -Action {
        # 只用同段相邻和锚帧两两的对建骨架模型：每段的轨迹不会被别处相像的画面带走，只是会慢慢偏
        New-Item -ItemType Directory -Path $skeletonDir | Out-Null
        $skeletonDatabase = Join-Path $skeletonDir 'database.db'
        Invoke-FilterPairs -Arguments @('skeleton', '--frames-dir', $FramesDir, '--database', $filteredDatabase,
            '--output', $skeletonDatabase, '--report', (Join-Path $skeletonDir 'skeleton_pairs.json')) | Out-Null
        $skeletonSparse = Join-Path $skeletonDir 'sparse'
        New-Item -ItemType Directory -Path $skeletonSparse | Out-Null
        Invoke-Colmap -Name 'sfm-skeleton-mapper' -ArgumentList @(
            'global_mapper', '--database_path', $skeletonDatabase, '--image_path', $FramesDir, '--output_path', $skeletonSparse)
        # 拿注册最多的那个模型来核对；images.bin 的大小随注册的帧数涨，用它挑
        $largest = @(Get-ChildItem -LiteralPath $skeletonSparse -Directory |
                Sort-Object { (Get-Item -LiteralPath (Join-Path $_.FullName 'images.bin')).Length } -Descending)[0]
        $skeletonText = Join-Path $skeletonDir 'text'
        New-Item -ItemType Directory -Path $skeletonText | Out-Null
        Invoke-Native -FilePath $SceneColmapExe -ArgumentList @(
            'model_converter', '--input_path', $largest.FullName, '--output_path', $skeletonText, '--output_type', 'TXT')
        # 核对离得远不远要用米，先按对齐的办法估出骨架的比例（只算变换，不套用）
        $skeletonAlignment = Join-Path $skeletonDir 'alignment'
        New-Item -ItemType Directory -Path $skeletonAlignment | Out-Null
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir 'run_b311-skeleton-align.log') -ArgumentList @(
            (Join-Path $PSScriptRoot 'align_world.py'), 'align', '--config', $Config, '--frames-dir', $FramesDir,
            '--model', $skeletonText, '--out-dir', $skeletonAlignment)
        '模型 {0}，比例 {1:N4} 米/单位' -f $largest.Name, (Get-Content -LiteralPath (Join-Path $skeletonAlignment 'alignment.json') -Raw -Encoding UTF8 | ConvertFrom-Json).scale
    }
    Invoke-SceneStep -Script $ScriptName -Step 'sfm-gate' -Action {
        # 其余的对拿骨架核对：离得太远、相对转角对不上、有一张不在骨架里的删掉
        $scale = (Get-Content -LiteralPath (Join-Path $skeletonDir 'alignment\alignment.json') -Raw -Encoding UTF8 | ConvertFrom-Json).scale
        Invoke-FilterPairs -Arguments @('gate', '--frames-dir', $FramesDir, '--database', $filteredDatabase,
            '--reference', (Join-Path $skeletonDir 'text'), '--scale', ([string]$scale), '--output', $gatedDatabase,
            '--report', (Join-Path $dir 'gated_pairs.json'))
    }
    Invoke-SceneStep -Script $ScriptName -Step "sfm-mapper-$Mapper" -Action {
        New-Item -ItemType Directory -Path $sparse | Out-Null
        $command = if ($Mapper -eq 'global') { 'global_mapper' } else { 'mapper' }
        Invoke-Colmap -Name "sfm-mapper-$Mapper" -ArgumentList @(
            $command, '--database_path', $gatedDatabase, '--image_path', $FramesDir, '--output_path', $sparse)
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

function Get-SfmCheck {
    $path = Join-Path $ColmapDir 'sfm_check.json'
    Assert-Exists -Paths @($path) -Hint '；先跑 -Step sfm'
    return Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Invoke-Refine {
    $sfm = Get-SfmCheck
    $trajectoryDir = Join-Path $ColmapDir 'trajectory'
    $cleaned = Join-Path $ColmapDir 'cleaned'
    $filtered = Join-Path $ColmapDir 'filtered'
    $adjusted = Join-Path $ColmapDir 'adjusted'
    $adjustedFiltered = Join-Path $ColmapDir 'adjusted_filtered'
    $adjustedText = Join-Path $ColmapDir 'text_adjusted'
    $weakList = Join-Path $ColmapDir 'weak_images.txt'
    foreach ($path in @($trajectoryDir, $cleaned, $filtered, $adjusted, $adjustedFiltered, $adjustedText, $RefinedModel, $RefinedText)) {
        New-StepOutput -Path $path -Root $ColmapDir -Force:$Force | Out-Null
    }

    Invoke-SceneStep -Script $ScriptName -Step 'refine-trajectory' -Action {
        # 按每段的轨迹去掉摆错位置的帧：高度不对的、跳出去又跳回来的几帧、远离别的段的整截；要用米，先估一次变换（不套用）
        $alignment = Join-Path $trajectoryDir 'alignment'
        New-Item -ItemType Directory -Path $alignment | Out-Null
        $model = Join-Path $ColmapDir ('text\' + $sfm.chosen)
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir 'run_b311-trajectory-align.log') -ArgumentList @(
            (Join-Path $PSScriptRoot 'align_world.py'), 'align', '--config', $Config, '--frames-dir', $FramesDir,
            '--model', $model, '--out-dir', $alignment)
        $list = Join-Path $trajectoryDir 'misplaced_images.txt'
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir 'run_b311-trajectory.log') -ArgumentList @(
            (Join-Path $PSScriptRoot 'trajectory.py'), 'clean', '--config', $Config, '--frames-dir', $FramesDir,
            '--model', $model, '--sim3', (Join-Path $alignment 'sim3.txt'), '--output', $list,
            '--report', (Join-Path $trajectoryDir 'trajectory.json'))
        Invoke-Colmap -Name 'refine-trajectory' -ArgumentList @(
            'image_deleter', '--input_path', (Join-Path $ColmapDir ('sparse\' + $sfm.chosen)), '--output_path', $cleaned,
            '--image_names_path', $list)
        (Get-Content -LiteralPath (Join-Path $trajectoryDir 'trajectory.json') -Raw -Encoding UTF8 | ConvertFrom-Json).summary
    }
    Invoke-SceneStep -Script $ScriptName -Step 'refine-filter' -Action {
        # 默认的门槛：重投影误差超过 4 像素、三角化夹角小于 1.5 度的点去掉
        Invoke-Colmap -Name 'refine-filter' -ArgumentList @('point_filtering', '--input_path', $cleaned, '--output_path', $filtered)
    }
    Invoke-SceneStep -Script $ScriptName -Step 'refine-adjust' -Action {
        Invoke-Colmap -Name 'refine-adjust' -ArgumentList @('bundle_adjuster', '--input_path', $filtered, '--output_path', $adjusted)
        # 平差会把个别只剩两三次观测的点推到很远、误差上万；按同样的门槛再过滤一次
        Invoke-Colmap -Name 'refine-filter-again' -ArgumentList @(
            'point_filtering', '--input_path', $adjusted, '--output_path', $adjustedFiltered)
        Invoke-Native -FilePath $SceneColmapExe -ArgumentList @(
            'model_converter', '--input_path', $adjustedFiltered, '--output_path', $adjustedText, '--output_type', 'TXT')
    }
    Invoke-SceneStep -Script $ScriptName -Step 'refine-weak' -Action {
        # 去掉一批弱帧后，和它们共有的三维点跟着少了，别的帧可能又落到门槛以下，所以最多反复三轮
        $source = $adjustedFiltered
        $sourceText = $adjustedText
        $removed = New-Object Collections.Generic.List[string]
        for ($round = 1; $round -le 3; $round++) {
            $list = Join-Path $ColmapDir "weak_images_$round.txt"
            Invoke-Native -FilePath $ScenePython -ArgumentList @(
                (Join-Path $PSScriptRoot 'check_b311.py'), 'weak', '--config', $Config, '--model', $sourceText, '--output', $list)
            $names = @(Get-Content -LiteralPath $list | Where-Object { $_ })
            if ($names.Count -eq 0) {
                break
            }
            $removed.AddRange([string[]]$names)
            $next = New-StepOutput -Path (Join-Path $ColmapDir "weak_round_$round") -Root $ColmapDir -Replace
            $nextText = New-StepOutput -Path (Join-Path $ColmapDir "weak_round_${round}_text") -Root $ColmapDir -Replace
            Invoke-Colmap -Name "refine-weak-$round" -ArgumentList @(
                'image_deleter', '--input_path', $source, '--output_path', $next, '--image_names_path', $list)
            Invoke-Native -FilePath $SceneColmapExe -ArgumentList @(
                'model_converter', '--input_path', $next, '--output_path', $nextText, '--output_type', 'TXT')
            $source = $next
            $sourceText = $nextText
        }
        Copy-Item -Path (Join-Path $source '*') -Destination $RefinedModel
        Copy-Item -Path (Join-Path $sourceText '*') -Destination $RefinedText
        [IO.File]::WriteAllLines($weakList, $removed.ToArray(), (New-Object Text.UTF8Encoding $false))
        '去掉 {0} 张，{1} 轮' -f $removed.Count, ($round - 1)
    }
    Invoke-SceneStep -Script $ScriptName -Step 'refine-check' -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'refine', '--config', $Config, '--frames-dir', $FramesDir,
            '--model', $RefinedText, '--colmap-dir', $ColmapDir)
        (Get-Content -LiteralPath (Join-Path $ColmapDir 'refine_check.json') -Raw -Encoding UTF8 | ConvertFrom-Json).summary
    }
}

function Invoke-Align {
    $refinePath = Join-Path $ColmapDir 'refine_check.json'
    Assert-Exists -Paths @($refinePath) -Hint '；先跑 -Step refine'
    $refined = Get-Content -LiteralPath $refinePath -Raw -Encoding UTF8 | ConvertFrom-Json
    $before = Get-DirSnapshot -Path $FramesDir
    $dir = New-StepOutput -Path $DatasetDir -Root $B311Root -Force:$Force
    New-Item -ItemType Directory -Path $AlignmentDir | Out-Null
    $aligned = Join-Path $AlignmentDir 'model'

    Invoke-SceneStep -Script $ScriptName -Step 'align-compute' -Action {
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir 'run_b311-align.log') -ArgumentList @(
            (Join-Path $PSScriptRoot 'align_world.py'), 'align', '--config', $Config, '--frames-dir', $FramesDir,
            '--model', $RefinedText, '--out-dir', $AlignmentDir)
        (Get-Content -LiteralPath (Join-Path $AlignmentDir 'alignment.json') -Raw -Encoding UTF8 | ConvertFrom-Json).scale
    }
    Invoke-SceneStep -Script $ScriptName -Step 'align-transform' -Action {
        New-Item -ItemType Directory -Path $aligned | Out-Null
        Invoke-Colmap -Name 'align-transform' -ArgumentList @(
            'model_transformer', '--input_path', $RefinedModel, '--output_path', $aligned,
            '--transform_path', (Join-Path $AlignmentDir 'sim3.txt'))
        $text = Join-Path $AlignmentDir 'model_text'
        New-Item -ItemType Directory -Path $text | Out-Null
        Invoke-Native -FilePath $SceneColmapExe -ArgumentList @(
            'model_converter', '--input_path', $aligned, '--output_path', $text, '--output_type', 'TXT')
    }
    Invoke-SceneStep -Script $ScriptName -Step 'align-undistort' -Action {
        # 去畸变把模型直接写在 sparse\（4.x 另有 frames.bin、rigs.bin），3DGS 只认 sparse\0；稠密重建用的 stereo\ 和脚本不要
        Invoke-Colmap -Name 'align-undistort' -ArgumentList @(
            'image_undistorter', '--image_path', $FramesDir, '--input_path', $aligned, '--output_path', $dir,
            '--output_type', 'COLMAP', '--jpeg_quality', "$($B311.colmap.undistort_jpeg_quality)")
        $sparse = Join-Path $dir 'sparse'
        $zero = Join-Path $sparse '0'
        New-Item -ItemType Directory -Path $zero | Out-Null
        Get-ChildItem -LiteralPath $sparse -File | Move-Item -Destination $zero
        Remove-Item -LiteralPath (Join-Path $dir 'stereo') -Recurse -Force
        Get-ChildItem -LiteralPath $dir -Filter 'run-colmap-*.sh' | Remove-Item -Force
        (@(Get-ChildItem -LiteralPath $zero -File) | ForEach-Object { $_.Name }) -join ','
    }
    Invoke-SceneStep -Script $ScriptName -Step 'align-half' -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'extract_frames.py'), 'half', '--src', (Join-Path $dir 'images'),
            '--dst', (Join-Path $dir 'images_2'), '--quality', "$($B311.colmap.undistort_jpeg_quality)")
    }
    Invoke-SceneStep -Script $ScriptName -Step 'align-check' -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'align', '--config', $Config, '--frames-dir', $FramesDir,
            '--alignment-dir', $AlignmentDir)
        Invoke-Python -WorkDir $GsDir -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'dataset', '--dataset', $dir, '--gs-dir', $GsDir, '--expected', "$($refined.registered)")
        if ((Get-DirSnapshot -Path $FramesDir) -ne $before) {
            throw '帧目录在对齐前后不一样'
        }
        (Get-Content -LiteralPath (Join-Path $AlignmentDir 'align_check.json') -Raw -Encoding UTF8 | ConvertFrom-Json).summary
    }
}

function Invoke-Candidates {
    Assert-Exists -Paths @((Join-Path $AlignmentDir 'model_text'), (Join-Path $DatasetDir 'images')) -Hint '；先跑 -Step align'
    # 第二个参考视角的候选补第一个没覆盖到的那一侧
    $suffix = if ($View -eq '2') { '2' } else { '' }
    Invoke-SceneStep -Script $ScriptName -Step "candidates$suffix" -Action {
        $out = New-StepOutput -Path (Join-Path $RefRoot "b311\candidates$suffix") -Root $RefRoot -Replace
        $arguments = @((Join-Path $PSScriptRoot 'ref_candidates.py'), '--config', $Config, '--frames-dir', $FramesDir,
            '--dataset', $DatasetDir, '--out-dir', $out)
        if ($View -eq '2') {
            $arguments += @('--complement', [string]$B311.reference.frame)
        }
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir "run_b311-candidates$suffix.log") -ArgumentList $arguments
        $out
    }
}

function Invoke-Train3dgs {
    # Source 是带 sparse\0 的数据集目录（全部帧的 dataset 或删帧后的 dataset_pruned）；图片都读 dataset\images_2
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Model,
        [Parameter(Mandatory)][string]$Name,
        [string]$Hint = '；先跑 -Step align'
    )
    $images = Join-Path $DatasetDir 'images_2'
    $inputs = @($images, (Join-Path $Source 'sparse\0'))
    Assert-Exists -Paths $inputs -Hint $Hint
    $before = @($inputs | ForEach-Object { Get-DirSnapshot -Path $_ }) -join "`n"
    $iterations = [int]$B311.train.iterations
    $out = New-StepOutput -Path $Model -Root $OutputRoot -Force:$Force
    $log = Join-Path $SceneLogsDir "run_b311-$Name.log"
    $samples = Join-Path $SceneLogsDir "run_b311-$Name-usage.csv"
    # 不加 --eval：全部帧参与训练，日志里的 PSNR 是 5 个训练视角的；图片放内存（--data_device cpu），不占显存
    # -i 给完整路径：3DGS 用 os.path.join 拼数据集目录和它，完整路径会原样保留，删帧后的数据集不用复制图片
    $arguments = @('train.py', '-s', $Source, '-m', $out, '-i', $images, '-r', '1', '--data_device', 'cpu',
        '--iterations', "$iterations", '--checkpoint_iterations', "$iterations")

    Invoke-SceneStep -Script $ScriptName -Step "$Name-train" -Action {
        $usage = Invoke-WithResourceSampling -SampleFile $samples -Action {
            Invoke-Python -WorkDir $GsDir -ArgumentList $arguments -LogPath $log
        }
        "$iterations 次迭代，$usage"
    }
    Invoke-SceneStep -Script $ScriptName -Step "$Name-check" -Action {
        $checkpoint = Join-Path $out "chkpnt$iterations.pth"
        Assert-Exists -Paths @($checkpoint, (Join-Path $out "point_cloud\iteration_$iterations\point_cloud.ply"))
        $check = Join-Path $PSScriptRoot 'check_flower.py'
        # 日志里只有 5 个随机的训练视角，只记录；门槛按全部帧的逐帧 PSNR 查（Invoke-ViewScores）
        Invoke-Native -FilePath $ScenePython -ArgumentList @($check, 'train-log', '--log', $log, '--split', 'train')
        Invoke-Native -FilePath $ScenePython -ArgumentList @($check, 'checkpoint', '--regs-dir', $RegsDir, '--path', $checkpoint)
        $after = @($inputs | ForEach-Object { Get-DirSnapshot -Path $_ }) -join "`n"
        if ($after -ne $before) {
            throw '数据集在训练前后不一样'
        }
        $out
    }
}

function Invoke-RenderViews {
    # render_views.py 在原版 3DGS 工作副本里渲染训练结果；Command 是子命令，Arguments 是它自己的参数
    param(
        [Parameter(Mandatory)][string]$Command,
        [Parameter(Mandatory)][string[]]$Arguments,
        [Parameter(Mandatory)][string]$Name,
        [string]$Model = $ModelDir,
        [int]$Iteration = [int]$B311.train.iterations,
        [string]$Hint = '；先跑 -Step 3dgs'
    )
    $iterations = $Iteration
    Assert-Exists -Paths @((Join-Path $Model "point_cloud\iteration_$iterations\point_cloud.ply")) -Hint $Hint
    Invoke-Python -WorkDir $GsDir -LogPath (Join-Path $SceneLogsDir "run_b311-$Name.log") -ArgumentList (@(
        (Join-Path $PSScriptRoot 'render_views.py'), $Command, '--gs-dir', $GsDir, '--model', $Model,
        '--iteration', "$iterations", '--dataset', $DatasetDir) + $Arguments)
}

function Invoke-Prune {
    $scores = New-StepOutput -Path $PruneDir -Root $B311Root -Force:$Force
    $pruned = New-StepOutput -Path $PrunedDir -Root $B311Root -Force:$Force
    $list = Join-Path $scores 'misplaced_views.txt'
    $sparse = Join-Path $pruned 'sparse\0'
    $text = Join-Path $pruned 'text'
    Invoke-SceneStep -Script $ScriptName -Step 'prune-score' -Action {
        Invoke-RenderViews -Name 'prune-score' -Model $ModelAllDir -Hint '；先跑 -Step 3dgs-all' -Command 'score' -Arguments @(
            '--min-psnr', "$($B311.prune.min_view_psnr)", '--out-dir', $scores)
        '{0} 张帧的 PSNR 低于 {1} dB' -f @(Get-Content -LiteralPath $list).Count, $B311.prune.min_view_psnr
    }
    Invoke-SceneStep -Script $ScriptName -Step 'prune-model' -Action {
        New-Item -ItemType Directory -Path $sparse, $text | Out-Null
        Invoke-Colmap -Name 'prune-model' -ArgumentList @(
            'image_deleter', '--input_path', (Join-Path $DatasetDir 'sparse\0'), '--output_path', $sparse, '--image_names_path', $list)
        Invoke-Native -FilePath $SceneColmapExe -ArgumentList @(
            'model_converter', '--input_path', $sparse, '--output_path', $text, '--output_type', 'TXT')
        $sparse
    }
    Invoke-SceneStep -Script $ScriptName -Step 'prune-check' -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'prune', '--config', $Config, '--prune-dir', $scores,
            '--before', (Join-Path $AlignmentDir 'model_text'), '--after', $text)
        # 用 3DGS 的读法读一遍删帧后的数据集；第一次读会写出 sparse\0\points3D.ply，所以放在训练前
        $kept = @(Get-Content -LiteralPath (Join-Path $scores 'view_scores.csv')).Count - 1 - @(Get-Content -LiteralPath $list).Count
        Invoke-Python -WorkDir $GsDir -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'dataset', '--dataset', $pruned, '--gs-dir', $GsDir,
            '--images', (Join-Path $DatasetDir 'images_2'), '--expected', "$kept")
        "剩 $kept 张"
    }
}

function Invoke-ViewScores {
    # 正式结果按全部参与训练的帧打分，查平均 PSNR
    $views = New-StepOutput -Path (Join-Path $ModelDir 'view_scores') -Root $OutputRoot -Replace
    Invoke-SceneStep -Script $ScriptName -Step '3dgs-views' -Action {
        Invoke-RenderViews -Name '3dgs-views' -Command 'score' -Arguments @(
            '--sparse', (Join-Path $PrunedDir 'sparse\0'), '--min-psnr', "$($B311.prune.min_view_psnr)", '--out-dir', $views)
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'views', '--config', $Config, '--scores', (Join-Path $views 'view_scores.csv'))
        $views
    }
}

function Invoke-Review {
    $out = New-StepOutput -Path (Join-Path $ReviewRoot 'b311') -Root $ReviewRoot -Replace
    Invoke-SceneStep -Script $ScriptName -Step 'review-render' -Action {
        Invoke-RenderViews -Name 'review' -Command 'ring' -Arguments @('--config', $Config, '--out-dir', $out)
        $out
    }
    Invoke-SceneStep -Script $ScriptName -Step 'review-check' -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'review', '--config', $Config, '--review-dir', $out, '--dataset', $DatasetDir)
        Join-Path $out 'ring_overview.jpg'
    }
}

function Invoke-Reference {
    # 第一个参考视角导出到 view，第二个（-View 2，补另一侧）导出到 view2
    if ($View -eq '2') {
        $frame = [string]$B311.reference.frame2
        $key, $folder = 'reference.frame2', 'view2'
    }
    else {
        $frame = [string]$B311.reference.frame
        $key, $folder = 'reference.frame', 'view'
    }
    if (-not $frame) {
        throw "先在 b311.json 的 $key 填挑中的帧（例如 0652_00229.jpg）"
    }
    $out = New-StepOutput -Path (Join-Path $RefRoot "b311\$folder") -Root $RefRoot -Force:$Force
    Invoke-SceneStep -Script $ScriptName -Step "ref-export-$folder" -Action {
        Invoke-RenderViews -Name "ref-$folder" -Command 'ref' -Arguments @('--frame', $frame, '--out-dir', $out)
        $frame
    }
    Invoke-SceneStep -Script $ScriptName -Step "ref-check-$folder" -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'ref', '--config', $Config, '--ref-dir', $out, '--dataset', $DatasetDir, '--frame', $frame)
        $out
    }
}

function Get-ViewSpec {
    # 一个参考视角用到的东西：帧名、导出的参考视角目录、ReGS 用的参考视角目录、参考图目录和输出名的后缀
    param([Parameter(Mandatory)][ValidateSet('1', '2')][string]$Number)
    if ($Number -eq '2') {
        return [pscustomobject]@{
            Number = '2'
            Frame = [string]$B311.reference.frame2
            ViewDir = Join-Path $RefsB311 'view2'
            RegsRef = Join-Path $RefsB311 'regs_ref2'
            PaintingSuffix = '_2'
            Prefix = 'ref2'
        }
    }
    return [pscustomobject]@{
        Number = '1'
        Frame = [string]$B311.reference.frame
        ViewDir = Join-Path $RefsB311 'view'
        RegsRef = Join-Path $RefsB311 'regs_ref'
        PaintingSuffix = ''
        Prefix = 'ref'
    }
}

function Get-StyleRun {
    # 一次风格化的名字和目录：b311_<节日小写>，第二个参考视角加 _v2，拼好的加 _merged；
    # -Iterations、-DensifyUntil 不是 b311.json 的值时算试跑，名字后加 _it<N>、_du<N>
    param([ValidateSet('1', '2', 'merged')][string]$Kind = $View)
    if (-not $Festival) {
        throw '风格化要给 -Festival（Christmas、Halloween、SpringFestival，试跑用 smoke）'
    }
    $formal = [int]$B311.stylize.iterations
    $count = if ($Iterations -gt 0) { $Iterations } else { $formal }
    $densify = if ($DensifyUntil -gt 0) { $DensifyUntil } else { [int]$B311.stylize.densify_until_iter }
    $name = 'b311_' + $Festival.ToLower()
    if ($Kind -eq '2') {
        $name += '_v2'
    }
    elseif ($Kind -eq 'merged') {
        $name += '_merged'
    }
    if ($count -ne $formal) {
        $name += "_it$count"
    }
    if ($densify -ne [int]$B311.stylize.densify_until_iter) {
        $name += "_du$densify"
    }
    if ($RunTag) {
        $name += '_' + $RunTag
    }
    $source = $PrunedDir
    if ($TrainDataset) {
        $source = Assert-UnderRoot -Path $TrainDataset -Root $B311Root
        Assert-Exists -Paths @((Join-Path $source 'sparse\0')) -Hint '；先建好这个数据集'
    }
    $model = Join-Path $StyledRoot $name
    # 每个参考视角：用哪张参考图（缩到训练尺寸、对准照片的 painting.png）检查；拼好的两个都查，参考图取自各自那次风格化
    if ($Kind -eq 'merged') {
        $views = @('1', '2') | ForEach-Object {
            $spec = Get-ViewSpec -Number $_
            $part = Get-StyleRun -Kind $_
            $spec | Add-Member -NotePropertyName Painting -NotePropertyValue (Join-Path $part.Model 'ref_input\painting.png') -PassThru |
                Add-Member -NotePropertyName PartModel -NotePropertyValue $part.Model -PassThru
        }
        $paintingDir = $null
    }
    else {
        $spec = Get-ViewSpec -Number $Kind
        $views = @($spec | Add-Member -NotePropertyName Painting -NotePropertyValue (Join-Path $model 'ref_input\painting.png') -PassThru)
        $paintingDir = Join-Path $RefsB311 ($Festival.ToLower() + $spec.PaintingSuffix)
    }
    return [pscustomobject]@{
        Name = $name
        Kind = $Kind
        Iterations = $count
        DensifyUntil = $densify
        Source = $source
        PaintingDir = $paintingDir
        Views = @($views)
        Model = $model
        Review = Join-Path $ReviewRoot $name
    }
}

function Get-Painting {
    # 组员的参考图：目录里正好一张 png 或 jpg，原图不动
    param([Parameter(Mandatory)][string]$Dir)
    Assert-Exists -Paths @($Dir) -Hint '；把组员的参考图放进这个目录'
    $files = @(Get-ChildItem -LiteralPath $Dir -File | Where-Object { $_.Extension -match '^\.(png|jpe?g)$' })
    if ($files.Count -ne 1) {
        throw "$Dir 里要正好有一张参考图（png 或 jpg），现在有 $($files.Count) 张"
    }
    return $files[0].FullName
}

function Invoke-RegsRef {
    # 风格化用的参考视角：已有、而且和现在的检查点、分辨率、帧名对得上就沿用，否则重建
    param([Parameter(Mandatory)]$Spec)
    $check = @((Join-Path $PSScriptRoot 'check_b311.py'), 'regs-ref', '--config', $Config, '--ref-dir', $Spec.RegsRef,
        '--view-dir', $Spec.ViewDir, '--dataset', $DatasetDir, '--checkpoint', $DailyCheckpoint, '--frame', $Spec.Frame)
    if (Test-Path -LiteralPath (Join-Path $Spec.RegsRef 'ref_view.json')) {
        try {
            Invoke-Native -FilePath $ScenePython -ArgumentList $check
            return '沿用已有的参考视角'
        }
        catch {
            Write-Host "已有的参考视角对不上，重建：$($_.Exception.Message)"
        }
    }
    $refHint = if ($Spec.Number -eq '2') { '；先跑 -Step 3dgs 和 -Step ref -View 2' } else { '；先跑 -Step 3dgs 和 -Step ref' }
    Assert-Exists -Paths @($DailyCheckpoint, (Join-Path $Spec.ViewDir 'ref_render.png')) -Hint $refHint
    $dir = New-StepOutput -Path $Spec.RegsRef -Root $RefsB311 -Replace
    # 读 dataset（全部帧）而不是删帧后的：参考视角那张帧一定在里面，两边的相机位姿一样
    Invoke-Python -WorkDir $RegsDir -LogPath (Join-Path $SceneLogsDir "run_b311-$(Split-Path -Leaf $Spec.RegsRef).log") -ArgumentList @(
        (Join-Path $PSScriptRoot 'make_ref_view.py'), 'frame', '--regs-dir', $RegsDir, '--dataset', $DatasetDir,
        '--images', (Join-Path $DatasetDir 'images_2'), '--frame', $Spec.Frame,
        '--resolution', "$($B311.stylize.resolution)", '--checkpoint', $DailyCheckpoint, '--out-dir', $dir)
    Invoke-Native -FilePath $ScenePython -ArgumentList $check
    '重建了参考视角'
}

function Invoke-Stylize {
    $run = Get-StyleRun
    $spec = $run.Views[0]
    $painting = Get-Painting -Dir $run.PaintingDir
    Invoke-SceneStep -Script $ScriptName -Step "stylize-ref-$($run.Name)" -Action { Invoke-RegsRef -Spec $spec }
    $model = New-StepOutput -Path $run.Model -Root $StyledRoot -Force:$Force
    # ReGS 从参考图所在的目录读 ref_view.pth、ref_view.png，所以这次运行的参考视角和缩好的参考图放在一起
    $inputDir = Join-Path $model 'ref_input'
    $photo = Join-Path $spec.ViewDir 'ref_photo.jpg'
    Invoke-SceneStep -Script $ScriptName -Step "stylize-align-$($run.Name)" -Action {
        # AI 画图或手工校正后常有整体拉伸：按边缘估一个仿射变换把参考图对准照片，原图不动
        Invoke-Native -FilePath $ScenePython -ArgumentList @((Join-Path $PSScriptRoot 'align_painting.py'), '--config', $Config,
            '--painting', $painting, '--photo', $photo, '--out-dir', $inputDir)
        (Get-Content -LiteralPath (Join-Path $inputDir 'painting_align.json') -Raw | ConvertFrom-Json).max_displacement_px
    }
    Invoke-SceneStep -Script $ScriptName -Step "stylize-painting-$($run.Name)" -Action {
        $arguments = @((Join-Path $PSScriptRoot 'check_b311.py'), 'painting', '--config', $Config,
            '--painting', (Join-Path $inputDir 'painting_aligned.png'), '--photo', $photo, '--ref-dir', $spec.RegsRef, '--out-dir', $inputDir)
        if ($PaintingReviewed) {
            $arguments += '--reviewed'
        }
        Invoke-Native -FilePath $ScenePython -ArgumentList $arguments
        foreach ($name in @('ref_view.pth', 'ref_view.png', 'ref_view.json')) {
            Copy-Item -LiteralPath (Join-Path $spec.RegsRef $name) -Destination $inputDir
        }
        $painting
    }

    $options = $B311.stylize
    $log = Join-Path $SceneLogsDir "run_b311-stylize-$($run.Name).log"
    $samples = Join-Path $SceneLogsDir "run_b311-stylize-$($run.Name)-usage.csv"
    # 照作者的 demo.sh；B311 不加 --eval（全部帧参与，和日常版一样），图片读 images_2 按 -r 缩小、放内存
    # -s 是删帧后的数据集，-i 给完整路径（同 Invoke-Train3dgs）；加密截止不随 -Iterations 缩短，短跑也经过几轮加密
    $arguments = @('train_ref.py', '-s', $run.Source, '-m', $model, '-i', (Join-Path $DatasetDir 'images_2'),
        '-r', "$($options.resolution)", '--data_device', 'cpu', '--convert_SHs_python', '--sh_degree', '3',
        '--start_checkpoint', $DailyCheckpoint, '--iterations', "$($run.Iterations)",
        '--densify_until_iter', "$($run.DensifyUntil)", '--densify_grad_threshold', "$($options.densify_grad_threshold)",
        '--ref_img', (Join-Path $inputDir 'painting.png'), '--scene_id', '-1')
    Invoke-SceneStep -Script $ScriptName -Step "stylize-train-$($run.Name)" -Action {
        $usage = Invoke-WithResourceSampling -SampleFile $samples -Action {
            Invoke-Python -WorkDir $RegsDir -ArgumentList $arguments -LogPath $log
        }
        "$($run.Iterations) 次迭代，$usage"
    }
    Invoke-SceneStep -Script $ScriptName -Step "stylize-check-$($run.Name)" -Action {
        Assert-Exists -Paths @((Join-Path $model "point_cloud\iteration_$($run.Iterations)\point_cloud.ply"))
        Invoke-Native -FilePath $ScenePython -ArgumentList @((Join-Path $PSScriptRoot 'check_flower.py'), 'train-log', '--log', $log)
        $model
    }
}

function Invoke-StyledReview {
    # 风格化结果（或拼好的）的环视图、深度和每个参考视角的渲染；查高斯数、参考视角和几何，拼好的两个参考视角各查一次
    param([Parameter(Mandatory)]$Run)
    $model = $Run.Model
    $hint = if ($Run.Kind -eq 'merged') { '；先跑 -Step merge' } else { '；先跑 -Step stylize' }
    $styledPly = Join-Path $model "point_cloud\iteration_$($Run.Iterations)\point_cloud.ply"
    Assert-Exists -Paths (@($styledPly) + @($Run.Views | ForEach-Object { $_.Painting })) -Hint $hint
    # 日常版的深度只渲染一次，放在日常版的复核目录里（-Step review 重建那个目录后会再渲染）
    $dailyDepth = Join-Path $ReviewRoot 'b311\ring_depth.npz'
    if (-not (Test-Path -LiteralPath $dailyDepth)) {
        Invoke-SceneStep -Script $ScriptName -Step 'review-depth' -Action {
            Invoke-RenderViews -Name 'review-depth' -Command 'depth' -Arguments @('--config', $Config, '--out-dir', (Join-Path $ReviewRoot 'b311'))
            $dailyDepth
        }
    }
    $out = New-StepOutput -Path $Run.Review -Root $ReviewRoot -Replace
    Invoke-SceneStep -Script $ScriptName -Step "styled-review-render-$($Run.Name)" -Action {
        $styled = @{ Model = $model; Iteration = $Run.Iterations; Hint = $hint }
        Invoke-RenderViews -Name "styled-review-$($Run.Name)" -Command 'ring' -Arguments @('--config', $Config, '--out-dir', $out) @styled
        Invoke-RenderViews -Name "styled-depth-$($Run.Name)" -Command 'depth' -Arguments @('--config', $Config, '--out-dir', $out) @styled
        foreach ($spec in $Run.Views) {
            $refOut = Join-Path $out $spec.Prefix
            New-Item -ItemType Directory -Path $refOut | Out-Null
            Invoke-RenderViews -Name "styled-$($spec.Prefix)-$($Run.Name)" -Command 'ref' -Arguments @('--frame', $spec.Frame, '--out-dir', $refOut) @styled
            # 并排看：参考图、参考视角风格化前、风格化后
            Copy-Item -LiteralPath $spec.Painting -Destination (Join-Path $out "$($spec.Prefix)_painting.png")
            Copy-Item -LiteralPath (Join-Path $spec.ViewDir 'ref_render.png') -Destination (Join-Path $out "$($spec.Prefix)_before.png")
            Copy-Item -LiteralPath (Join-Path $refOut 'ref_render.png') -Destination (Join-Path $out "$($spec.Prefix)_after.png")
        }
        $out
    }
    Invoke-SceneStep -Script $ScriptName -Step "styled-review-check-$($Run.Name)" -Action {
        Invoke-Native -FilePath $ScenePython -ArgumentList @(
            (Join-Path $PSScriptRoot 'check_b311.py'), 'review', '--config', $Config, '--review-dir', $out, '--dataset', $DatasetDir)
        foreach ($spec in $Run.Views) {
            $result = if ($spec.Number -eq '2') { 'stylize_check2.json' } else { 'stylize_check.json' }
            $arguments = @(
                (Join-Path $PSScriptRoot 'check_b311.py'), 'stylize', '--config', $Config,
                '--styled-ply', $styledPly, '--daily-ply', $DailyPly,
                '--painting', $spec.Painting, '--daily-ref', (Join-Path $spec.ViewDir 'ref_render.png'),
                '--styled-ref', (Join-Path $out "$($spec.Prefix)\ref_render.png"), '--daily-depth', $dailyDepth,
                '--styled-depth', (Join-Path $out 'ring_depth.npz'), '--output', (Join-Path $out $result))
            # 拼好的：每个参考视角里都有一部分取自另一份，参考图的 PSNR 只记不判（两份各自复核时已判过）
            if ($Run.Kind -eq 'merged') {
                $arguments += '--gain-report-only'
            }
            Invoke-Native -FilePath $ScenePython -ArgumentList $arguments
        }
        Join-Path $out 'ring_overview.jpg'
    }
}

function Invoke-Merge {
    # 两个参考视角各自风格化的结果从同一个日常版出发、几何对齐，按位置各取一边拼成一份
    $run = Get-StyleRun -Kind 'merged'
    $plyName = "point_cloud\iteration_$($run.Iterations)\point_cloud.ply"
    $parts = @($run.Views | ForEach-Object { Join-Path $_.PartModel $plyName })
    Assert-Exists -Paths $parts -Hint '；两个参考视角都先跑 -Step stylize（第二个加 -View 2）'
    $model = New-StepOutput -Path $run.Model -Root $StyledRoot -Force:$Force
    $ply = Join-Path $model $plyName
    New-Item -ItemType Directory -Path (Split-Path -Parent $ply) | Out-Null
    $arguments = @(
        (Join-Path $PSScriptRoot 'merge_styled.py'),
        '--ply-a', $parts[0], '--camera-a', (Join-Path $run.Views[0].ViewDir 'ref_camera.json'),
        '--ply-b', $parts[1], '--camera-b', (Join-Path $run.Views[1].ViewDir 'ref_camera.json'),
        '--out-ply', $ply, '--stats', (Join-Path $model 'merge.json'))
    # b311.json 给了分界偏航角时按扇区分（第二个视角斜着看到的门口一带画得糊，划给第一份）
    if ($B311.merge -and $B311.merge.seam_yaw_deg) {
        $arguments += @('--seams') + @($B311.merge.seam_yaw_deg | ForEach-Object { "$_" })
    }
    Invoke-SceneStep -Script $ScriptName -Step "merge-$($run.Name)" -Action {
        Invoke-Native -FilePath $ScenePython -LogPath (Join-Path $SceneLogsDir "run_b311-merge-$($run.Name).log") -ArgumentList $arguments
        $ply
    }
    Invoke-StyledReview -Run $run
}

switch ($Step) {
    'frames' { Invoke-ExtractFrames }
    'sfm' { Invoke-Sfm }
    'refine' { Invoke-Refine }
    'align' { Invoke-Align }
    'candidates' { Invoke-Candidates }
    '3dgs-all' { Invoke-Train3dgs -Source $DatasetDir -Model $ModelAllDir -Name '3dgs-all' }
    'prune' { Invoke-Prune }
    '3dgs' {
        Invoke-Train3dgs -Source $PrunedDir -Model $ModelDir -Name '3dgs' -Hint '；先跑 -Step prune'
        Invoke-ViewScores
    }
    'review' { Invoke-Review }
    'ref' { Invoke-Reference }
    'stylize' { Invoke-Stylize }
    'styled-review' { Invoke-StyledReview -Run (Get-StyleRun) }
    'merge' { Invoke-Merge }
}

'RUN_B311_{0}_DONE' -f $Step.ToUpper()
