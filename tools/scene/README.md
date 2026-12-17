# tools/scene：3DGS 重建与 ReGS 风格化的流程脚本

属于 scene 模块，规划见 `docs/plans/scene/regs_reproduction/`（flower 复现）和 `docs/plans/scene/b311_reconstruction/`（B311 教室重建）。脚本在 Windows 开发机上运行（PowerShell 5.1 加 conda 环境 `regs`）；工作副本、数据、产出和日志都在仓库外的数据目录里。

## 前提

- Windows，NVIDIA 驱动，CUDA 12.8 工具包。

- VS 2022，装有 MSVC 14.38 工具集（编译两个 CUDA 扩展用）。

- miniconda，默认在用户目录的 `miniconda3`；装在别处时先设环境变量 `CONDA_EXE`。

- 数据目录、环境位置、VS 路径与这台开发机不同时，改 `scene_env.ps1` 开头几行。

## 文件

| 文件 | 做什么 |
|---|---|
| `scene_env.ps1` | 共享配置：路径、钉住的第三方提交和 COLMAP 版本、B311 原片根目录、环境变量；记日志、调用命令、建输出目录（只动某个根目录之下）、采样显存等共用函数；其余 `.ps1` 都先加载它 |
| `requirements-regs.txt` | 环境里要装的包 |
| `requirements-regs.lock.txt` | 跑通后导出的完整版本，重建时对照 |
| `setup_env.ps1` | 建 conda 环境 `regs`，装包，核对 PyTorch 能用 GPU |
| `prepare_work.ps1` | 建两份工作副本：克隆、检出钉住的提交、打补丁、编译两个 CUDA 扩展 |
| `smoke_test.py` | 冒烟测试：环境、两个扩展的前向和反向、两份工作副本里的脚本能导入 |
| `fetch_data.py` | 下载并整理 LLFF flower 和 Ref-NPR 的参考图，检查两边都读得出，写数据清单；`--verify` 按清单重算哈希 |
| `run_flower.ps1` | 跑 flower 流程的一步（`3dgs`、`ref`、`regs`、`render`），每步按退出码、产物和日志里的结束标记判断成败 |
| `align_painting.py` | 由 `run_b311.ps1 -Step stylize` 调用：把组员的参考图对准照片（训练尺寸上分块量平移、加权拟合仿射，几轮收敛），写对齐后的图、变换和前后的分块平移 |
| `make_ref_view.py` | 生成 ReGS 要的参考视角：`spiral`（不带子命令时就是它）由 `run_flower.ps1 -Step ref` 调用，重建 flower 螺旋路径上的那一帧并留下对齐检查图；`frame` 由 `run_b311.ps1 -Step stylize` 调用，按数据集里参考视角那张帧自己的相机、在训练尺寸上建 |
| `check_flower.py` | 由 `run_flower.ps1` 调用，检查每一步的产物：训练日志的结束标记和 PSNR、ReGS 能否读入检查点、参考视角对不对得上、渲染图齐不齐；前两项 B311 也用（`train-log --split train` 看训练视角） |
| `image_metrics.py` | 几个图像度量：清晰度（拉普拉斯方差）、边缘图、相关系数、两张边缘图之间的整体和分块平移；抽帧、参考视角核对、参考图对齐共用 |
| `setup_colmap.ps1` | 下载 COLMAP 和词汇树、核对哈希、解压到数据目录的 `tools\`；`-Probe` 用几帧走一遍 COLMAP 全流程 |
| `b311.json` | B311 的参数：抽帧（原片子目录、段数、锚帧时长、窗口、JPEG 质量、内存预算）、COLMAP 和筛配对、轨迹、各步检查的门槛、对齐、候选、训练、环视图、参考视角、风格化（`stylize`：分辨率、迭代次数、加密、检查的门槛） |
| `run_b311.ps1` | 跑 B311 流程的一步（`frames`、`sfm`、`refine`、`align`、`candidates`、`3dgs-all`、`prune`、`3dgs`、`review`、`ref`，节日风格化 `stylize`、`styled-review`、`merge`），每步按退出码、产物和结束标记判断成败 |
| `extract_frames.py` | 由 `run_b311.ps1` 调用：从原片挑帧；`measure-load` 按 3DGS 的载入方式量每帧内存；`half` 给训练缩一半的图 |
| `filter_pairs.py` | 由 `run_b311.ps1 -Step sfm` 调用：建模前筛掉配错的对（画面转了半圈才配上的、和骨架模型对不上的）；`self-test` 自测 |
| `trajectory.py` | 由 `run_b311.ps1 -Step refine` 调用：按每段的相机轨迹找摆错位置的帧，列成删除名单；`self-test` 自测 |
| `align_world.py` | 由 `run_b311.ps1 -Step align` 调用：算把 COLMAP 模型摆进教室世界坐标的相似变换，写变换文件、`alignment.json` 和俯视图；`self-test` 子命令用造出来的教室自测 |
| `ref_candidates.py` | 由 `run_b311.ps1 -Step candidates` 调用：参考视角候选的打分、筛选和缩略图 |
| `merge_styled.py` | 由 `run_b311.ps1 -Step merge` 调用：两个参考视角各自风格化的 `.ply` 按位置拼成一份（以记号为中心，高斯的水平方向离哪个参考视角的朝向近就取哪一份），写分边的统计 |
| `render_views.py` | 由 `run_b311.ps1` 的 `prune`、`3dgs`、`review`、`ref` 调用，在原版 3DGS 工作副本里渲染训练结果：按每张帧自己的相机逐帧打分（`score`）；记号处的环视图（`ring`）；导出参考视角的原图、渲染图、相机参数和边缘叠图（`ref`）；环视相机下的深度（`depth`，风格化前后比几何）。原版 3DGS 的结果和 ReGS 只有基础颜色的结果都认 |
| `colmap_model.py` | 读 COLMAP 的文本模型（相机、图像、三维点），四元数转旋转、相机中心 |
| `check_b311.py` | 检查 B311 每一步的产物：抽帧（`frames`）、COLMAP 试跑（`probe`）、建模（`sfm`）、弱帧名单（`weak`）、平差（`refine`）、对齐（`align`）、数据集（`dataset`，在原版 3DGS 工作副本里读）、环视图（`review`）、参考视角（`ref`）；风格化用的参考视角（`regs-ref`）、组员的参考图（`painting`）、风格化的结果（`stylize`） |
| `patches/` | 对第三方代码的全部改动，按仓库分目录 |

## 怎么跑

在 PowerShell 里进入本目录：

1. 建环境：`powershell -ExecutionPolicy Bypass -File setup_env.ps1`。最后一行是 `SETUP_ENV_DONE`。

2. 建工作副本并编译：`powershell -ExecutionPolicy Bypass -File prepare_work.ps1`。
   - 默认从本仓库的 `external/ReGS`、`external/gaussian-splatting` 克隆，这两个子仓库要先初始化：`git submodule update --init external/ReGS external/gaussian-splatting`。
   - 也可以用 `-ReGSSource`、`-GaussianSplattingSource` 指定 Git bundle 或别处的克隆。
   - 工作副本已存在时加 `-Force` 删掉重建。
   - 最后一行是 `PREPARE_WORK_DONE`。

3. 冒烟测试：先 `. .\scene_env.ps1`，再 `& $ScenePython smoke_test.py`。最后一行是 `SMOKE_TEST_OK` 才算通过。

4. 数据：同样先加载 `scene_env.ps1`，再 `& $ScenePython fetch_data.py`。最后一行是 `FETCH_DATA_DONE`。
   - 已整理过要重建，加 `--force`。
   - 想用自己下载的 LLFF 压缩包（比如官方的 `nerf_llff_data.zip`），加 `--llff-zip <路径>`。
   - 之后随时可以 `fetch_data.py --verify` 核对数据没被改过，最后一行是 `VERIFY_DATA_OK`。

5. 3DGS 训练：`powershell -ExecutionPolicy Bypass -File run_flower.ps1 -Step 3dgs`。在 5090 上约 6 分钟，会占满显卡。最后一行是 `RUN_FLOWER_3DGS_DONE`。
   - 输出在数据目录的 `output\3dgs\flower\`，完整日志在 `logs\run_flower-3dgs-flower.log`。
   - 想先试一下，加 `-Iterations 1000 -RunName flower-trial`，不到一分钟，输出放在别的目录。
   - 输出已存在要重跑，加 `-Force`。

6. 参考视角：`run_flower.ps1 -Step ref`。从上一步的 `output\3dgs\flower\` 生成 `data\refs\flower\`，几十秒。最后一行是 `RUN_FLOWER_REF_DONE`。
   - 参考视角是螺旋路径 120 帧里的第 112 帧（Ref-NPR 的配置）。脚本把 120 帧都渲染一遍，和参考图比边缘；第 112 帧或紧挨着它的一帧最像才算通过。
   - 对齐检查图拷到 `review\ref_view\`：`align_overlay.png` 是两张图各半叠加，`align_edges.png` 里参考图的边缘是红、渲染图的是绿，重合处是黄。风格化前先看一眼构图对不对得上。

7. ReGS 风格化：`run_flower.ps1 -Step regs`。参数照作者的 `demo.sh`，3000 次迭代，输出在 `output\regs\flower_blue\`。最后一行是 `RUN_FLOWER_REGS_DONE`。
   - 第一次运行会下载 VGG16 的预训练权重到 `cache\torch\`，要能连上 PyTorch 的下载地址。
   - 试跑加 `-Iterations 300 -RunName flower_blue-trial`。

8. 渲染：`run_flower.ps1 -Step render`（试跑的结果加同样的 `-Iterations`、`-RunName`）。最后一行是 `RUN_FLOWER_RENDER_DONE`。
   - 渲染图在 `output\regs\flower_blue\` 的 `video\`（螺旋路径 120 帧，能写出来时还有 `final_video.mp4`）、`train\`、`test\` 下。
   - 复核用的几张图拷到 `review\flower_blue\`：参考图 `reference.png`，参考视角风格化前后 `ref_view_before.png`、`ref_view_after.png`，螺旋路径上的几帧 `spiral_*.png`（第 0、15、30、45、90 帧），能写出来时还有视频。

## B311 教室

原片在 `D:\Projects\Unity\FestivalSIM-Data\b311\raw\<拍摄日期>\`，只读；根目录写在 `scene_env.ps1`，拍摄日期的子目录写在 `b311.json`。

1. 装 COLMAP：`powershell -ExecutionPolicy Bypass -File setup_colmap.ps1`。下载约 395 MB 的 Windows CUDA 版和 69 MB 的词汇树，按钉住的 SHA256 核对，装到数据目录的 `tools\colmap-<版本>\`。最后一行是 `SETUP_COLMAP_DONE`。
   - 要连 GitHub；用代理时设好 `HTTPS_PROXY`（下载用 `curl.exe`，它认这个变量）。
   - 下载的包留在 `cache\`，重装（`-Force`）不用再下。

2. 抽帧：`run_b311.ps1 -Step frames`。并行解码全部原片（默认 6 个进程，`-Workers` 可改），在 5090 那台开发机上约 9 分钟。最后一行是 `RUN_B311_FRAMES_DONE`。
   - 每段开头、结尾各 2 秒里挑最清楚的一帧作锚帧（拍摄者站在地上的记号处），中间每 1 秒挑最清楚的一帧，VR 站位那几段（`b311.json` 的 `vr_station`）每 0.5 秒一帧；原尺寸存成 JPEG，在 `data\b311\frames\`，文件名是"段号_帧号.jpg"。
   - `frames.csv` 每帧一行（段号、帧号、时间、清晰度、类别）；`videos.json` 每段的帧率、帧数、时长；`frames_check.json` 是检查结果和清晰度分布；`load_measure.json` 是载入内存的实测和推算。
   - 抽帧前后各记一次原片的文件名、大小、修改时间（`logs\b311-raw-snapshot.txt`），不一样就判失败。
   - 已抽过要重来，加 `-Force`。

3. COLMAP 试跑：`setup_colmap.ps1 -Probe`，要先抽好帧。取 `b311.json` 指定那一段的前 30 张帧，在 `data\b311\colmap_probe\` 下走一遍提特征、顺序配对、全局建模、转文本、比例 2 的变换、去畸变；GPU 不行的步骤自动退回 CPU。结果在 `logs\colmap_probe.json`。

4. 建模：`run_b311.ps1 -Step sfm`，输出在 `data\b311\colmap\`。提特征、三种配对（同段相邻、画面相似、锚帧两两）约 28 分钟，用 GPU；然后筛掉配错的对再建模，约 35 分钟，只用 CPU。
   - 教室里成排的桌椅到处一样，画面相似配对会把不同地方的帧配在一起，所以建模前分三步筛：删掉画面转了半圈才配上的对；只用同段相邻和锚帧的对建骨架模型（`skeleton\`）；其余的对拿骨架核对，离得太远、相对转角对不上的删掉。每步各存一份数据库，原来的 `database.db` 不动；删了多少写在 `rotated_pairs.json`、`skeleton\skeleton_pairs.json`、`gated_pairs.json`。
   - 只想换建模方式、不重新配对，加 `-ReuseMatches`。
   - 结果查过的写在 `sfm_check.json`：注册比例、各段在不在、倒着放的帧。

5. 平差：`run_b311.ps1 -Step refine`，输出在 `colmap\refined\`，约 45 分钟，只用 CPU。先按轨迹去掉摆错位置的帧（名单和理由在 `colmap\trajectory\`），再过滤三维点、整体平差、去掉观测太少的帧；检查结果在 `refine_check.json`。

6. 对齐：`run_b311.ps1 -Step align`，输出在 `data\b311\dataset\`（`images\`、`images_2\`、`sparse\0\`），约 1.5 分钟。对齐的数和俯视图在 `dataset\alignment\`（`alignment.json`、`top_view.png`）。

7. 参考视角候选：`run_b311.ps1 -Step candidates`，输出在 `data\refs\b311\candidates\`（`candidates.jpg` 拼图、`candidates.csv` 打分表）。

8. 3DGS 训练分三步。教室里成排的桌椅一样，建模后仍有一些帧被摆到了"另一组一样的桌椅"那里，训练时会造成重影；先用全部帧训练一次，靠它把这些帧挑出来，去掉再训练。
   - `run_b311.ps1 -Step 3dgs-all`：用全部帧（`images_2`）训练 30000 次，输出在 `output\3dgs\b311_all\`，约 35 分钟，会占满显卡（显存峰值约 29 GB）、约用 35 GB 内存（图片放在内存里）。
   - `run_b311.ps1 -Step prune`：用上一步的结果按每张帧自己的相机渲染、和原图比，PSNR 低于 18 dB 的算摆错（`data\b311\prune\` 下的 `view_scores.csv`、`misplaced_views.txt`），从模型里去掉，写到 `data\b311\dataset_pruned\sparse\0\`，约 5 分钟。去掉的超过两成判失败。
   - `run_b311.ps1 -Step 3dgs`：用去掉摆错帧的模型再训练，输出在 `output\3dgs\b311\`（正式结果），图片仍读 `dataset\images_2\`。训练完再逐帧打分（`output\3dgs\b311\view_scores\`），平均 PSNR 低于 23 dB 判失败；日志里 5 个随机训练视角的 PSNR 只记录。
   - 完整日志在 `logs\run_b311-3dgs-all.log`、`run_b311-3dgs.log`，`scene-steps.log` 里记显存和内存的峰值。

9. 环视图：`run_b311.ps1 -Step review`，输出在 `review\b311\`，一两分钟。站在记号上方 1.6 米，每 45 度、俯仰 −20、0、20 度各一张，共 24 张；`ring_overview.jpg` 是总览（每行一个俯仰，从左到右朝向 0～315 度，0 度朝 +Z）。

10. 参考视角导出：先在 `b311.json` 的 `reference.frame` 填挑中的帧（例如 `0652_00229.jpg`），再 `run_b311.ps1 -Step ref`，输出在 `data\refs\b311\view\`：`ref_photo.jpg`（去畸变的原图，给画参考图的同学照着画）、`ref_render.png`（同一相机的渲染图）、`ref_camera.json`（相机参数，含 Unity 坐标里的位置和朝向）、`ref_check.png`（原图的边缘红、渲染图的绿，重合处发黄）。渲染图和原图的边缘相关低于 0.5 判失败。
    - 第二个参考视角（补第一张没看到的那一侧）：`b311.json` 的 `reference.frame2` 填帧名，`run_b311.ps1 -Step ref -View 2` 导出到 `data\refs\b311\view2\`，文件和检查同上。

11. 节日风格化（`docs/plans/scene/stylization/`）：
    - 把组员的参考图放进 `data\refs\b311\<节日小写>\`（`christmas`、`halloween`、`springfestival`），目录里只放这一张 png 或 jpg，原图不会被改。
    - `run_b311.ps1 -Step stylize -Festival <Christmas|Halloween|SpringFestival>`：
      - 第一次先在 `data\refs\b311\regs_ref\` 建 ReGS 用的参考视角（`make_ref_view.py frame`）；日常版重训过或 `b311.json` 的分辨率改了，会自动重建。
      - 先对齐：`align_painting.py` 按边缘估一个仿射变换，把参考图对准照片（AI 画图或手工校正后常有整体拉伸），结果和变换在 `ref_input\painting_aligned.png`、`painting_align.json`；要挪的位移超过上限（`b311.json`）时停下。
      - 再查对齐后的图：尺寸要是照片（3826×2137）的整数分之一；缩到训练尺寸后整体和分块都不能挪动；轮廓和照片差得多时停下，叠图在 `output\regs\b311_<节日小写>\ref_input\painting_edges.png`（红是参考图的边缘、绿是照片的），看过没问题加 `-PaintingReviewed -Force` 重跑。某一块挪得超过上限时同样停下，那一块的叠图放大写成 `ref_input\painting_tile_<行>_<列>.png`；画上新加的纹理、重画的电线也会把分块平移带偏，看过轮廓对得上就加 `-PaintingReviewed`（只放过轮廓和分块这两项，尺寸和整体平移照查）。
      - ReGS 从日常版检查点开始风格化，输出在 `output\regs\b311_<节日小写>\`；参考视角和缩好的参考图在它的 `ref_input\`（ReGS 从参考图所在的目录读参考视角）。
    - `run_b311.ps1 -Step styled-review -Festival <同上>`：输出在 `review\b311_<节日小写>\`：环视图和总览、`ring_depth.npz`、`ref_painting.png`（参考图）、`ref_before.png`、`ref_after.png`（参考视角上风格化前后）、`stylize_check.json`。查高斯数涨了多少、参考视角上是否比风格化前明显接近参考图、环视相机下的深度和日常版是否一致（日常版的深度第一次时渲染到 `review\b311\ring_depth.npz`）。
    - 第二个参考视角（补第一张没看到的那一侧）：第二张参考图放进 `data\refs\b311\<节日小写>_2\`，`stylize` 和 `styled-review` 加 `-View 2`。ReGS 用的参考视角在 `data\refs\b311\regs_ref2\`，输出名在节日后加 `_v2`（`output\regs\b311_<节日小写>_v2\`、`review\b311_<节日小写>_v2\`）；复核目录里这个视角的文件以 `ref2` 开头，结果是 `stylize_check2.json`。
    - `run_b311.ps1 -Step merge -Festival <同上>`：两个视角都风格化过以后，按位置拼成一份到 `output\regs\b311_<节日小写>_merged\`（`merge.json` 记两边各取了多少、分界在哪两个偏航角），再出环视图、按两个参考视角各查一次，到 `review\b311_<节日小写>_merged\`。每个参考视角里都有一部分取自另一份、本来就不照这张参考图，所以拼好的结果上参考图的 PSNR 只记不判（两份各自 `styled-review` 时已判过），只判高斯数和深度。默认的分界是过记号的一条竖直平面（离哪个参考视角的朝向近归哪份）；`b311.json` 的 `merge.seam_yaw_deg` 给了两个偏航角时改按扇区分，含第一个视角朝向的那段归第一份。B311 现在是 45 和 143 度，第二份只管这一段（蓝窗帘那头的墙和窗帘）：第二个视角斜着看到的两侧墙面（门口一带偏航约 8～37 度、右后方的柱子和墙约 144～185 度）画成深色糊斑，划给第一份。环视图里朝分界那两个方向的图能看到接缝。
    - `-Iterations N` 不是 `b311.json` 的值时算试跑，目录名后加 `_it<N>`；`-Festival smoke` 是阶段 1 用试验参考图跑通用的（第二张试验图在 `smoke_2\`）。
    - 对照实验：`-DensifyUntil N` 改加密截止（目录名加 `_du<N>`）；`-TrainDataset <目录>` 换训练用的数据集（`data\b311` 下带 `sparse\0` 的目录，图片仍读 `dataset\images_2`）；`-RunTag <后缀>` 给目录名加后缀。复核和拼接时给同样的 `-Iterations`、`-DensifyUntil`、`-RunTag`。

已有输出时这几步都要加 `-Force` 才重跑（候选和环视图每次都重建）。

Python 脚本从 `scene_env.ps1` 设的环境变量 `SCENE_DATA_ROOT` 取数据目录，所以要在加载过它的 PowerShell 里运行；也可以用 `--data-root` 直接给。

每一步除了看退出码，还要看最后那一行：ReGS 带的光栅器原来有调试用的 `exit()`，会让进程以退出码 0 提前结束。

## 工作副本

`prepare_work.ps1` 在数据目录的 `work\` 下各建一份工作副本，按这个顺序：

1. 关掉换行转换克隆，检出 `scene_env.ps1` 里钉住的提交，`origin` 改回上游地址。

2. 用 `git am` 按文件名顺序打上 `patches/<仓库>/` 下的补丁。

3. ReGS 再加一个本地提交，删掉作者提交的 Linux 构建产物（`submodules/simple-knn/build/`、`simple_knn.egg-info/`）。删除二进制文件的补丁要带上整个文件，超过仓库单文件 1 MiB 的上限，所以由脚本删。

4. 把两份工作副本的源码树哈希写进 `logs\source-trees.txt`。两次准备结果相同，哈希就相同。

5. 在 VS 的 x64 编译环境里，把 ReGS 带的 `diff-gaussian-rasterization`、`simple-knn` 编译装进环境。原版 3DGS 共用这两个扩展：CUDA 源码与它钉住的版本一致，它自己的嵌套子仓库不初始化。

## 补丁

| 补丁 | 改了什么 | 为什么 |
|---|---|---|
| `regs/0001` | 删掉光栅器 Python 包里的调试 `print` 和两处 `exit()`，文件恢复成上游 `59f5f77` 的内容 | 否则训练在第一次光栅化时就以退出码 0 结束 |
| `regs/0002` | `train_ref.py` 三处 `torch.load` 加 `weights_only=False` | PyTorch 2.6 起默认只读张量，读不了检查点元组和 `Camera` 对象 |
| `regs/0003` | `train_ref.py` 的预计算改成逐个视角一遍做完：深度、可见掩码、VGG 匹配放内存，训练循环每次只把挑中视角那份搬进显存；各视角的内容图算完匹配就丢，风格匹配的模板常驻显存。`nnfm.py` 的 `compute_cache` 拆成 `prepare_cache`、`compute_view_cache`（原函数保留）。另外打印预计算和各阶段的用时、变换后有效像素数、显存峰值 | 原来缓存整个运行都留在显存，B311 上千个视角放不下；挑视角、损失和超参数一处不改 |
| `regs/0004` | `camera_utils.py`：`-r` 没给时仍是作者写死的 1/4，给了就照它 | 读预先缩小一半的 `images_2` 时用 `-r 1` 或 `-r 2`，不用先解码原尺寸的大图；不给 `-r` 的运行和原来一样 |
| `regs/0005` | `train_ref.py`：读完检查点后放掉模型没取走的部分；预计算时关掉梯度；预计算每个视角做完、训练时缓存超过显存的 70%，都把没在用的缓存还回去 | 每个视角渲染时要的缓冲大小不同，PyTorch 缓存的显存越积越多；这台机器的驱动开着"CUDA 系统内存回退"，显存不够时不报错，溢到系统内存里，B311 第一次试跑因此很慢，第二次把内存用光了；几处都不改数值 |
| `gaussian-splatting/0001` | 读 COLMAP 时把 SIMPLE_RADIAL 相机当作针孔 | 和 ReGS 的读法一致，两边才读出同一组相机 |

补丁在别处的临时克隆里改好、提交，用 `git format-patch --zero-commit --no-signature` 导出到这里。不改算法和默认超参数。

## 数据

`fetch_data.py` 把数据放在数据目录的 `data\` 下：

- `flower_llff\`：LLFF 的 flower 场景，34 张原图（`images\`）、COLMAP 结果（`sparse\0\`，另加预先生成的 `points3D.ply`）、`poses_bounds.npy`、许可文件。来源是 nerfbaselines 在 Hugging Face 上按场景打的包，地址、提交号和哈希写在脚本里；NeRF 官方 Google Drive 上的压缩包匿名下载要登录。

- `ref_case\flower_blue\`：Ref-NPR 给 flower 做的蓝色风格参考图 `style_blue_flower.png`（实际是 1008×756 的 JPEG）和 `data_config.json`（参考视角是螺旋路径上的第 112 帧）。

- `refs\flower\`：`run_flower.ps1 -Step ref` 生成，不在数据清单里。`ref_view.pth`（参考相机）、`ref_view.png`（这个视角的 3DGS 渲染图）、`flower_blue.png`（参考图原样拷贝），以及对齐检查的两张图和 `align_scores.json`。

- `manifest.json`：数据清单，记来源、许可、两边读取检查的结果和每个文件的哈希。

下载的压缩包留在 `cache\downloads\`，重跑不用再下。

## 日志

- `logs\scene-steps.log`：每步一行，依次是时间、脚本、步骤、`ok` 或 `FAIL`、用时、说明，用 Tab 分隔。

- `logs\source-trees.txt`：最近一次准备的源码树哈希。

- `logs\run_flower-<步骤>-<运行名>.log`：`run_flower.ps1` 各步训练、渲染的完整输出（参考视角一步只有一份，叫 `run_flower-ref.log`）；同名的 `-gpu.csv` 是运行期间每秒的整卡显存和整机已用内存（MB，逗号分隔）。

- `logs\run_b311-<步骤>.log`：B311 各步的完整输出（COLMAP 各子命令、对齐、候选、训练、渲染各一份）；`run_b311-3dgs-all-usage.csv`、`run_b311-3dgs-usage.csv` 是训练期间的显存和内存采样；`logs\colmap_probe.json`：COLMAP 试跑每步的参数、用时、成败和检查结果，各步的 COLMAP 日志在 `data\b311\colmap_probe\` 下。

- 其他命令的完整输出打在控制台；要留存时自己重定向到文件。

## 许可

- LLFF 数据：CC BY 3.0 Unported，许可文件随数据在 `flower_llff\license_CC_BY.txt`。

- Ref-NPR 的参考图：随 Ref-NPR（dvlab-research/Ref-NPR）发布，仓库许可是 Apache-2.0，参考图没有单独的许可说明。

- COLMAP（colmap/colmap）：BSD-3-Clause，许可正文在安装目录的 `COLMAP.bat` 开头。Windows 包里附带 108 个第三方 DLL，包里没有它们的许可文件；按各库通常的许可（未逐个核对版本）：Qt 6、GMP、MPFR 是 LGPL-3.0，SuiteSparse 的 SPQR 是 GPL-2.0 以上，Boost、Ceres、glog、OpenBLAS、OpenImageIO、ONNX Runtime 等是 BSD、Apache 或 MIT 一类。我们只在开发机上运行它，不随项目分发；要转发 COLMAP 本身时再逐个核对。

- COLMAP 的词汇树 `vocab_tree_faiss_flickr100K_words256K.bin`：随 COLMAP 3.11.1 发布，没有单独的许可说明。

- 原版 3DGS（graphdeco-inria/gaussian-splatting）、ReGS（HarukiYqM/Reference-based-Scene-Stylization）和它们带的光栅器、`simple-knn` 都用 Inria 的 Gaussian-Splatting License，只允许非商业的研究和评估用途。`patches/` 是对它们的修改，受同样的约束。
