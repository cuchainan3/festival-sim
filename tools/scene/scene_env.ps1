# scene 模块流程脚本的共享配置：路径、钉住的第三方提交、环境变量和几个辅助函数
# 其余脚本用 . "$PSScriptRoot\scene_env.ps1" 加载；换机器时只改这里
# 只设当前进程的环境变量，不改系统设置

# 数据根目录：工作副本、数据、产出、日志、下载缓存都在它下面，在仓库外
$SceneDataRoot = 'D:\Projects\Unity\FestivalSIM-Data\regs'
$SceneWorkDir = Join-Path $SceneDataRoot 'work'
$SceneLogsDir = Join-Path $SceneDataRoot 'logs'
$SceneCacheDir = Join-Path $SceneDataRoot 'cache'
$SceneStepLog = Join-Path $SceneLogsDir 'scene-steps.log'

# conda 环境；conda 本体默认在用户目录的 miniconda3，装在别处时先设 CONDA_EXE
$SceneCondaExe = if ($env:CONDA_EXE) { $env:CONDA_EXE } else { Join-Path $env:USERPROFILE 'miniconda3\Scripts\conda.exe' }
$SceneEnvPrefix = 'D:\DevEnvs\Conda\envs\regs'
$ScenePythonVersion = '3.11'
$ScenePython = Join-Path $SceneEnvPrefix 'python.exe'

# 编译 CUDA 扩展用的 VS 2022 x64 环境；14.38 是这台机器上编过 simple_knn 的工具集
$SceneVcVars = 'D:\Microsoft\Visual Studio\VC\Auxiliary\Build\vcvars64.bat'
$SceneVcVarsVersion = '14.38'
$SceneCudaPath = if ($env:CUDA_PATH_V12_8) { $env:CUDA_PATH_V12_8 } else { 'C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v12.8' }

# 第三方仓库：钉住的提交、上游地址、补丁目录（tools/scene/patches/ 下）
$SceneRepos = [ordered]@{
    'ReGS' = @{
        Commit = '080080af80661fb7bca682a245f4ac505b2f21a5'
        Url = 'https://github.com/HarukiYqM/Reference-based-Scene-Stylization'
        Patches = 'regs'
    }
    'gaussian-splatting' = @{
        Commit = '472689c0dc70417448fb451bf529ae532d32c095'
        Url = 'https://github.com/graphdeco-inria/gaussian-splatting'
        Patches = 'gaussian-splatting'
    }
}

# 工作副本里由脚本做的提交用固定身份，不依赖机器上的 Git 配置；提交者不影响源码树哈希
$SceneGitIdentity = @('-c', 'user.name=FestivalSIM prepare_work', '-c', 'user.email=prepare_work@localhost')

# 不在 conda 环境里的独立工具，装在数据目录下
$SceneToolsDir = Join-Path $SceneDataRoot 'tools'

# COLMAP：钉住的版本、Windows CUDA 版的包和它的 SHA256（GitHub 发布页给出）
# 词汇树用 COLMAP 源码 retrieval/resources.h 里默认的那份，哈希也取自那里
$SceneColmap = @{
    Version = '4.2.1'
    Url = 'https://github.com/colmap/colmap/releases/download/4.2.1/colmap-x64-windows-cuda.zip'
    Sha256 = 'e9c5cbd84c2ea986d2e970a2473fc2d2e6b34a2cdcf5d3df2765c319a63af881'
    VocabTreeUrl = 'https://github.com/colmap/colmap/releases/download/3.11.1/vocab_tree_faiss_flickr100K_words256K.bin'
    VocabTreeSha256 = '96ca8ec8ea60b1f73465aaf2c401fd3b3ca75cdba2d3c50d6a2f6f760f275ddc'
}
$SceneColmapDir = Join-Path $SceneToolsDir ('colmap-' + $SceneColmap.Version)
$SceneColmapExe = Join-Path $SceneColmapDir 'bin\colmap.exe'
$SceneVocabTree = Join-Path $SceneToolsDir 'vocab_tree_faiss_flickr100K_words256K.bin'

# B311 的原片根目录，只读；b311.json 写拍摄日期的子目录
$SceneB311RawRoot = 'D:\Projects\Unity\FestivalSIM-Data\b311\raw'

# Python 脚本从这个变量取数据目录，路径只写在这一处
$env:SCENE_DATA_ROOT = $SceneDataRoot
$env:TORCH_CUDA_ARCH_LIST = '12.0'
$env:TORCH_HOME = Join-Path $SceneCacheDir 'torch'
$env:DISTUTILS_USE_SDK = '1'
$env:PYTHONUTF8 = '1'
$env:CUDA_HOME = $SceneCudaPath
$env:CUDA_PATH = $SceneCudaPath

# PYTHONUTF8 让 Python 以 UTF-8 输出；控制台按 UTF-8 解码，中文才不乱码
# 没有控制台的进程设不了，跳过即可，不影响运行
try {
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
    $OutputEncoding = New-Object Text.UTF8Encoding $false
}
catch {
}

# 直接调用环境里的 python.exe 而不激活 conda 环境，所以把环境的几个目录放到 PATH 前面
$env:Path = @(
    $SceneEnvPrefix,
    (Join-Path $SceneEnvPrefix 'Library\bin'),
    (Join-Path $SceneEnvPrefix 'Scripts'),
    (Join-Path $SceneCudaPath 'bin'),
    $env:Path
) -join ';'

# 环境里 conda-forge 的 openssl 在激活时设这两个变量指向它自带的证书，不激活就照它设
if (-not $env:SSL_CERT_FILE) {
    $env:SSL_CERT_FILE = Join-Path $SceneEnvPrefix 'Library\ssl\cacert.pem'
}
if (-not $env:SSL_CERT_DIR) {
    $env:SSL_CERT_DIR = Join-Path $SceneEnvPrefix 'Library\ssl\certs'
}

function Initialize-SceneDirs {
    foreach ($dir in @($SceneDataRoot, $SceneWorkDir, $SceneLogsDir, $SceneCacheDir, $SceneToolsDir)) {
        if (-not (Test-Path -LiteralPath $dir)) {
            New-Item -ItemType Directory -Path $dir | Out-Null
        }
    }
}

function Write-SceneLog {
    param(
        [Parameter(Mandatory)][string]$Script,
        [Parameter(Mandatory)][string]$Step,
        [Parameter(Mandatory)][string]$Status,
        [double]$Seconds = 0,
        [string]$Detail = ''
    )
    $fields = @((Get-Date -Format 'yyyy-MM-ddTHH:mm:ss'), $Script, $Step, $Status, ('{0:F1}s' -f $Seconds), $Detail)
    $line = $fields -join "`t"
    Add-Content -LiteralPath $SceneStepLog -Value $line -Encoding UTF8
    Write-Host ('[{0}] {1} {2} {3:F1}s {4}' -f $Script, $Step, $Status, $Seconds, $Detail)
}

function Invoke-SceneStep {
    # 运行一步并计时，把成败记进 scene-steps.log；失败时记下原因再抛出
    param(
        [Parameter(Mandatory)][string]$Script,
        [Parameter(Mandatory)][string]$Step,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        $detail = & $Action
    }
    catch {
        $watch.Stop()
        Write-SceneLog -Script $Script -Step $Step -Status 'FAIL' -Seconds $watch.Elapsed.TotalSeconds -Detail $_.Exception.Message
        throw
    }
    $watch.Stop()
    Write-SceneLog -Script $Script -Step $Step -Status 'ok' -Seconds $watch.Elapsed.TotalSeconds -Detail ([string]$detail)
}

function Invoke-Native {
    # PowerShell 5.1 在输出被重定向时会把原生命令的 stderr 包成错误记录，Stop 下会中断
    # 这里临时改为 Continue，把输出原样打到控制台，按退出码判断成败
    # 给了 LogPath 时输出同时写进这个文件（UTF-8，覆盖），调用方再从里面找结束标记
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$ArgumentList = @(),
        [string]$LogPath
    )
    $saved = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $writer = $null
    if ($LogPath) {
        $writer = New-Object IO.StreamWriter($LogPath, $false, (New-Object Text.UTF8Encoding $false))
        $writer.AutoFlush = $true
    }
    try {
        & $FilePath @ArgumentList 2>&1 | ForEach-Object {
            # stderr 的行被包成错误记录；空行的错误记录转成字符串会变成类型名，所以取消息本身
            $line = if ($_ -is [Management.Automation.ErrorRecord]) { $_.Exception.Message } else { "$_" }
            if ($writer) { $writer.WriteLine($line) }
            $line
        } | Out-Host
        $code = $LASTEXITCODE
    }
    finally {
        if ($writer) { $writer.Dispose() }
        $ErrorActionPreference = $saved
    }
    if ($code -ne 0) {
        throw ('命令失败（退出码 {0}）：{1} {2}' -f $code, $FilePath, ($ArgumentList -join ' '))
    }
}

function Get-NativeOutput {
    # 取原生命令的标准输出（如 git rev-parse），失败时抛出
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [string[]]$ArgumentList = @()
    )
    $output = & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw ('命令失败（退出码 {0}）：{1} {2}' -f $LASTEXITCODE, $FilePath, ($ArgumentList -join ' '))
    }
    return $output
}

function Import-SceneVsEnv {
    # 在当前进程加载 VS 的 x64 编译环境（vcvars64.bat 设的 PATH、INCLUDE、LIB 等）
    if (-not (Test-Path -LiteralPath $SceneVcVars)) {
        throw "找不到 vcvars64.bat：$SceneVcVars"
    }
    $lines = & cmd.exe /d /c call $SceneVcVars "-vcvars_ver=$SceneVcVarsVersion" '>nul' '&&' 'set'
    if ($LASTEXITCODE -ne 0) {
        throw "vcvars64.bat 失败（退出码 $LASTEXITCODE），工具集 $SceneVcVarsVersion 可能没装"
    }
    foreach ($line in $lines) {
        if ($line -match '^([^=]+)=(.*)$') {
            Set-Item -Path ('env:' + $Matches[1]) -Value $Matches[2]
        }
    }
    $cl = Get-Command cl.exe -ErrorAction SilentlyContinue
    if (-not $cl) {
        throw '加载 VS 编译环境后仍找不到 cl.exe'
    }
    return $cl.Source
}

function Assert-UnderRoot {
    # 返回规范化的完整路径；不在 Root 之下（含 Root 本身）就抛出，防止路径配错时删到、写到别处
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Root
    )
    $full = [IO.Path]::GetFullPath($Path)
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
    if (-not $full.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝使用 $rootFull 以外的路径：$full"
    }
    return $full
}

function New-StepOutput {
    # 建一步的输出目录，只动 Root 之下的路径；已存在时要 -Force 才删掉重建
    # -Replace 用于复核目录这类拷贝出来的目录，总是重建
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Root,
        [switch]$Force,
        [switch]$Replace
    )
    $full = Assert-UnderRoot -Path $Path -Root $Root
    if (Test-Path -LiteralPath $full) {
        if (-not ($Force -or $Replace)) {
            throw "输出已存在：$full；要重跑请加 -Force"
        }
        Remove-Item -LiteralPath $full -Recurse -Force
    }
    New-Item -ItemType Directory -Path $full | Out-Null
    return $full
}

function Assert-Exists {
    param([Parameter(Mandatory)][string[]]$Paths, [string]$Hint = '')
    foreach ($path in $Paths) {
        if (-not (Test-Path -LiteralPath $path)) {
            throw "缺少：$path$Hint"
        }
    }
}

function Get-GpuMemoryUsed {
    return [int](Get-NativeOutput -FilePath 'nvidia-smi.exe' -ArgumentList @('--query-gpu=memory.used', '--format=csv,noheader,nounits') | Select-Object -First 1)
}

function Get-SystemMemoryUsed {
    # 整机已用的物理内存（MB）：总量减去可用的，包括别的程序
    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    return [int](($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1024)
}

function Invoke-WithResourceSampling {
    # 运行期间在后台作业里每秒查一次整卡显存和整机已用内存，按"显存,内存"（MB）追加到文件，结束后取最大值
    # 两项都是整机的数，包括桌面和别的程序，所以同时记开始前的值
    # 不用 nvidia-smi 自己的 -lms -f 循环：它把输出攒在缓冲里，被结束时一行也没写进文件
    param(
        [Parameter(Mandatory)][string]$SampleFile,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $gpuBefore = Get-GpuMemoryUsed
    $ramBefore = Get-SystemMemoryUsed
    Set-Content -LiteralPath $SampleFile -Value @() -Encoding Ascii
    $smi = (Get-Command nvidia-smi.exe).Source
    $sampler = Start-Job -ArgumentList $smi, $SampleFile -ScriptBlock {
        param($Smi, $File)
        # 作业在另一个进程里，调不到 Get-SystemMemoryUsed，内存照它的算法再写一遍
        while ($true) {
            $gpu = & $Smi --query-gpu=memory.used --format=csv,noheader,nounits | Select-Object -First 1
            $os = Get-CimInstance -ClassName Win32_OperatingSystem
            $ram = [int](($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) / 1024)
            Add-Content -LiteralPath $File -Value ('{0},{1}' -f "$gpu".Trim(), $ram) -Encoding Ascii
            Start-Sleep -Seconds 1
        }
    }
    try {
        & $Action
    }
    finally {
        Stop-Job -Job $sampler
        Remove-Job -Job $sampler -Force
    }
    $rows = @(Get-Content -LiteralPath $SampleFile | Where-Object { $_ -match '^\s*\d+,\d+\s*$' } | ForEach-Object { , ([int[]]($_.Trim() -split ',')) })
    $gpuPeak = ($rows | ForEach-Object { $_[0] } | Measure-Object -Maximum).Maximum
    $ramPeak = ($rows | ForEach-Object { $_[1] } | Measure-Object -Maximum).Maximum
    return ('整卡显存峰值 {0} MB（开始前 {1} MB），整机内存峰值 {2:F1} GB（开始前 {3:F1} GB），{4} 个采样' -f
        $gpuPeak, $gpuBefore, ($ramPeak / 1024), ($ramBefore / 1024), $rows.Count)
}

function Invoke-Python {
    # 在某份工作副本目录里运行 Python，输出另存日志时给 LogPath
    param(
        [Parameter(Mandatory)][string]$WorkDir,
        [Parameter(Mandatory)][string[]]$ArgumentList,
        [string]$LogPath
    )
    Push-Location $WorkDir
    try {
        Invoke-Native -FilePath $ScenePython -ArgumentList $ArgumentList -LogPath $LogPath
    }
    finally {
        Pop-Location
    }
}
