# 节日开发说明

给做节日的同学。这里讲怎样新建一个节日、节日场景里要守哪几条约定、怎样拿到手和麦克风的数据、群里发的 3DGS 教室和手势数据放哪。节日里做什么、代码怎么组织，由你自己定。

节日切换、手和麦克风的数据入口、触碰捏合挥手吹气这些现成的判断（工具箱）都能用了；工具箱可用可不用。挥手的阈值已按 12-08 录的手势数据校准过；捏合、吹气的阈值还是估计值，在头显上看过后可能还会调。

## 框架是什么样的

- **主场景** `Assets/FestivalSIM/Scenes/Main.unity` 一直在：头显相机、空手的 XR Origin、节日切换、手和麦克风的读取都在这里，全工程只有这一份。它由工具生成，不要在 Editor 里改它。

- **每个节日一个场景**，放在 `Assets/FestivalSIM/Scenes/Festivals/`，切到它时叠加加载进来，切走时整个卸掉。节日之间的顺序写在 `Assets/FestivalSIM/ScriptableObjects/FestivalSequence.asset` 里。

- **每个节日一个代码目录** `Assets/FestivalSIM/Scripts/<节日名>/`，有自己的程序集定义 `FestivalSIM.<节日名>.asmdef`，命名空间写 `FestivalSIM.<节日名>`。

- 现在的顺序是 `Daily`（日常教室）、`Christmas`、`Halloween`、`SpringFestival`。后三个是工具建好的空场景（根物体、灯、教室），由做节日的同学往里做；它们还没有代码目录，要写代码时打开那个场景，菜单 **FestivalSIM → 给当前节日建代码目录**。示例 `Sample` 在 `Scenes/Dev/`，不在顺序里（见下面"示例节日"）。

## 新建一个节日

1. 菜单 **FestivalSIM → 新建节日**，在弹出的保存框里输入节日名，保存在默认的 `Scenes/Festivals/` 里。

2. 节日名用英文，以大写字母开头，只有字母和数字，例如 `Halloween`、`SpringFestival`。它会成为场景名、目录名、程序集名和命名空间，起好以后不要随便改。

3. 命令会建好：
   - 节日场景：只有一个根物体（名字就是节日名，挂着 `FestivalScene`），下面有一盏平行光。
   - 代码目录和程序集定义：已经引用了框架（`FestivalSIM.Flow`、`FestivalSIM.Interaction`）、XR Hands、XR Core Utils、XR Interaction Toolkit、Input System、UGUI；要用别的包，自己在程序集定义里加。
   - 节日顺序里加上这个节日（排在最后，可以在 `FestivalSequence.asset` 的 Inspector 里调顺序）。

4. 刚建好时 Console 里会有一条黄色警告"……will not be compiled, because it has no scripts"：程序集里还没有脚本。在 `Scripts/<节日名>/` 里写了第一个脚本，它就没了。

## 在 Editor 里试

- **打开自己的节日场景直接按 Play** 就行：会自动从主场景起、从你这个节日开始。按 Play 时会先问要不要存盘，因为节日场景是从磁盘重新加载的，不存的话看到的是上次存的样子。

- 打开别的场景（例如 `Scenes/Dev/` 下的录制场景）按 Play，照常从那个场景开始。

- **没接头显时**自动换成 XRI 的模拟器，并直接进入"模拟手"的模式。怎样移动头和手，看 Game 窗口里模拟器自己的面板。
  - **换手型**（默认换右手，按住 Shift 换左手）：M 捏合（Pinch）、K 抓握（Grab）、N 戳（Poke）、L 竖拇指（Thumb）、P 握拳（Fist）、O 张开（Open）；再按一次同一个键换回来。
  - 框架另外用了两个模拟器没占的键：**PageDown** 切到下一个节日；**按住 PageUp** 假装在吹气（麦克风电平变成 0.3）。
  - 模拟手挥不出切换：模拟器的手手指朝前、掌心朝下，对不上录制的挥手手型。在 Editor 里切节日用 PageDown。
  - 按键前先点一下 Game 窗口，让它拿到键盘。

- Game 窗口左上角的调试显示写着当前节日、最近一次没切成功的原因、手在不在、两只手捏没捏住、麦克风电平。

- **工具箱检查场景** `Scenes/Dev/InteractionCheck.unity`：打开它按 Play，可以试碰、捏、挥手、吹气和靠近高亮（见下面"工具箱"）。

## 节日场景的约定

框架只要求这几条，结构检查会查第 1、2、3、5 条：

1. **所有东西放在唯一的根物体下面**（就是挂 `FestivalScene` 的那个）。场景里不要有第二个根物体。

2. **不放只在主场景里有的东西**：相机、`AudioListener`、`EventSystem`、XR Origin、`XR Interaction Manager`。要用 XRI 的可交互组件（例如 `XRGrabInteractable`）时，它会自己找到主场景里的那个 `XR Interaction Manager`。

3. **`Scenes/Festivals/` 里只放顺序里的节日。** 试验用的场景放别处。改了节日场景的名字或挪了位置，要跟着改 `FestivalSequence.asset` 里的路径。

4. **灯由节日自己管**：主场景不放灯，切到哪个节日，光照就跟着那个节日的场景。主场景的相机是黑背景（3DGS 教室在黑底上训练），节日的天空盒不显示。

5. **教室由工具放，不要动它**：每个节日场景的根物体下有一个 `Classroom` 物体，是这个节日那份 3DGS 教室（菜单 **FestivalSIM → 给当前节日场景放教室** 放的）。不要改、删、挪它，也不要往它下面放东西（唯一可以改的是它上面 `FestivalClassroom` 的两项光点和声音，见"切换时的光点和声音"）；你的东西照常放在根物体下面，对着教室摆。没解压教室的压缩包时，`Classroom` 物体在、但看不到教室，不影响别的。

6. **运行时生成的物体**挂到根物体下面，或者等 `Entered` 之后再生成；不要用 `DontDestroyOnLoad`。原因见下面"先后"。

7. **麦克风只由框架打开**，节日里不要自己调 `Microphone.Start`，用 `FestivalRuntime.Microphone` 读。

## 拿框架的数据

节日脚本从静态入口 `FestivalRuntime` 拿框架的东西，在 `Awake` 里就能用：

| 属性 | 是什么 |
|---|---|
| `FestivalRuntime.Flow` | 节日切换（`FestivalFlow`） |
| `FestivalRuntime.Hands` | 手（`HandTracking`）：`IsTracked(Handedness)`、`TryGetJointPose(Handedness, XRHandJointID, out Pose)`，关节是世界坐标 |
| `FestivalRuntime.Microphone` | 麦克风（`MicrophoneInput`）：`Level` 是最近约 50 毫秒的音量（0～1），`ReadRecent(Span<float>)` 取最近的样本 |
| `FestivalRuntime.Head` | 头显相机的 `Transform` |
| `FestivalRuntime.Origin` | `XROrigin` |

主场景没就绪时这些都返回 null（例如退出 Play 时各场景销毁的先后不定），用之前判断一下。例子：

```csharp
using FestivalSIM.Flow;
using FestivalSIM.Interaction;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Halloween
{
    public sealed class PumpkinLamp : MonoBehaviour
    {
        [SerializeField]
        FestivalScene _festival;

        void OnEnable()
        {
            _festival.Entered += OnEntered;
        }

        void OnDisable()
        {
            _festival.Entered -= OnEntered;
        }

        void OnEntered()
        {
            // 放音乐、开始互动
        }

        void Update()
        {
            HandTracking hands = FestivalRuntime.Hands;
            if (hands != null && hands.TryGetJointPose(Handedness.Right, XRHandJointID.IndexTip, out Pose tip))
            {
                // tip.position 是右手食指尖的世界坐标
            }

            MicrophoneInput microphone = FestivalRuntime.Microphone;
            float level = microphone != null ? microphone.Level : 0f;
        }
    }
}
```

手的数据也可以直接用 XR Hands 自己的接口；XRI 的可交互组件也能直接用。用不用框架的工具箱都行，见下一节。

## 工具箱（可用可不用）

在 `Scripts/Interaction/Toolkit/`，命名空间 `FestivalSIM.Interaction.Toolkit`。要用哪个，就把组件挂到自己节日场景的物体上；不用就不挂，自己从 `FestivalRuntime` 读数据判断也行。这些组件会自己找到主场景的手和麦克风，不用接引用。每个判断都有 C# 事件，也有 Inspector 里的 `UnityEvent`。

| 组件 | 做什么 | 怎么用 |
|---|---|---|
| `HandColliders` | 两只手各六个触发碰撞体（五个指尖、手掌），跟着手走 | 节日里放一个（主场景没放）。你的物体要有碰撞体，在 `OnTriggerEnter(Collider other)` 里用 `other.TryGetComponent(out HandContact contact)` 认出是手，`contact.Hand`、`contact.Part` 是哪只手的哪个部位 |
| `PinchDetector` | 一只手的捏合（拇指尖碰食指尖） | 设 `Hand`；`IsPinching`、`PinchPosition`，事件 `PinchStarted`、`PinchEnded` |
| `WaveDetector` | 挥手：手举到胸口以上，往一边扫一下（15 厘米以上）再往回扫一下，先往哪边都行；手型要像 12-08 录的挥手（手指朝上、伸开，掌心朝前），每一下里至少一半的帧对得上 | 事件 `Waved(哪只手, 手掌位置)` |
| `BlowDetector` | 吹气：麦克风电平够大、持续够久 | 可以设一个 `Target`，只有对着它吹（在头正前方 1 米内）才算；`IsBlowing`，事件 `BlowStarted`、`BlowEnded` |
| `ProximityHighlight` | 手靠近时物体变色 | 挂到物体上；它改的是材质的 `_BaseColor`，物体自己也用 `MaterialPropertyBlock` 改颜色时会互相覆盖 |
| `InteractionHint` | 世界空间的提示文字，始终转向人 | 挂在世界空间画布上，接一个 `Text`；`Show("文字")`、`Hide()` |
| `FistLocomotion` | 握拳前进、单手张开左右移转向、双手张开后退（平滑移动，头显里可能晕，用前先试） | 挂到节日场景的物体上，主场景的 XR Origin 要有 `CharacterController`；交互时用 `SetInteractionBlocked(自己, true)` 暂停移动。Editor 里没接头显时 F 前进、K 后退、J/L 转向 |

几件要知道的事：

- **捏住拿起东西**：主场景已经把两只手的捏合接进了 XRI 的抓取。物体挂 XRI 的 `XRGrabInteractable`（会自动加 `Rigidbody`），手靠近后捏合就能拿起，松开放下，不用写代码。

- **挥手会切走当前节日**：主场景的挥手接在切换上。你的节日想自己用挥手做别的事时，先把 `AllowLeave` 设成 false，不然一挥就切走了。

- **手的碰撞体在 Ignore Raycast 层**，你自己的射线打不到它们；它们是触发器，不会推开东西。

- **阈值**：挥手的在 `ScriptableObjects/WaveSettings.asset` 里调（见"调切换效果和挥手的参数"），按录制数据定过；捏合、吹气的在各组件的 Inspector 里调，还是估计值。

**节日自己的代码放 `Scripts/<节日名>/`**（带自己的程序集，菜单"给当前节日建代码目录"建），不要放进 `Scripts/Interaction/`：框架一改就会牵连。素材按类型放 `Models/`、`Textures/`、`Materials/`、`Animations/`、`Prefabs/`、`Audio/`、`Shaders/` 下的节日子目录；同一个东西有几个版本、文件重名时，各放一个子目录（例如 `Models/SpringFestival/瑞狮/`、`瑞狮油画版/`）；`.blend` 源文件、预览图、录屏不进项目，自己留着或交给我们存档。

检查场景 `Scenes/Dev/InteractionCheck.unity` 用到了上面每一样，代码在 `Scripts/InteractionCheck/`（`TouchColorCheck` 是"认出手碰到了自己"的写法），可以照着看。

## 进入和离开的先后

切到你的节日时：

1. 你的场景加载进来，场景里物体的 `Awake`、`OnEnable` 先执行。这时**活动场景还是上一个节日**：在这两个回调里 `Instantiate` 出来的物体，不挂到根物体下面就会落进别的场景，跟着别的场景被卸掉。

2. 框架检查你的场景（唯一的根物体、挂着 `FestivalScene`）。不通过就卸掉你的场景，留在原来的节日。

3. 通过后，你的场景成为活动场景，上一个节日收到 `Leaving`。

4. **从手掌扩散**：以挥手的手掌为球心，球里是你的节日（教室和你的东西），球外还是上一个节日，约 2.5 秒铺满房间。扩散期间你的东西先看不见，球面扫到它时才显示出来；上一个节日的东西在球面扫到时消失。

5. 扩散完，上一个节日被卸载；卸载完成后，你的节日收到 **`Entered`**。要等"真正进来"再做的事（放音乐、开始互动）接在这里。`Start` 比 `Entered` 早两三秒。

切走时：你的节日先收到 **`Leaving`**（这时下一个节日已经加载好），扩散的两三秒里你的场景还在，然后才卸载，物体的 `OnDisable`、`OnDestroy` 随之执行。`Leaving` 之后不要再生成新的物体、不要再开始新的效果。切换失败时你什么都收不到。

扩散只管"看得见的物体"（带 `Renderer` 的：网格、粒子、线等），按物体包围盒的中心算球面是否扫到。它用的是 `Renderer.forceRenderingOff`，不碰 `enabled`：你在 `Start` 里关掉的渲染器，扩散后还是关的；你自己也不要在扩散期间改 `forceRenderingOff`。画布（UI）、灯、声音不跟着扩散，进来时直接有。

`Entered`、`Leaving` 有 C# 事件和 Inspector 里的 `UnityEvent` 两份，不写代码也能在 Inspector 里接。`FestivalScene.IsEntered` 告诉你是不是已经进来了。

## 控制切换

- **暂时不让切走**：把 `FestivalScene.AllowLeave` 设成 false（例如互动进行到一半），完了再设回 true。Inspector 里也能勾。

- **自己发起切换**：`FestivalRuntime.Flow.RequestNext(位置)` 切到下一个，`RequestSwitch("节日名", 位置)` 切到某个节日。"位置"是触发切换的地方（例如手掌），扩散从这里开始。返回 false 表示被拒绝，原因在 `LastProblem`。

- 这些情况会被拒绝：正在切换、当前节日不让切走、目标就是当前节日、顺序里没有这个名字。

- 切换成功发 `Switched(上一个节日名, 新节日)`，没进去发 `SwitchFailed(节日名, 原因)`。

## 示例节日 Sample

`Scenes/Dev/Sample.unity` 和 `Scripts/Sample/` 演示两件事（它不在顺序里，要看就打开它按 Play）：

- `SampleStatusDisplay`：从 `FestivalRuntime` 读手在不在、麦克风电平，显示在状态牌上。

- `SampleLeaveLock`：进入后 3 秒内不让切走，演示 `Entered` 和 `AllowLeave`。

`Daily`、`Sample` 两个场景由工具生成（菜单 **FestivalSIM → 生成起步节日（Daily 放教室、Sample）**），重新生成会覆盖，不要在这两个场景里做自己的东西。

## 自己跑结构检查

菜单 **Window → General → Test Runner**，选 **EditMode**，展开找到 `FestivalScenesTests`，点 **Run Selected**。它会检查：顺序资产里的路径都在、名字不重复、和 `Scenes/Festivals/` 里的场景一一对应；每个节日场景（和工具箱检查场景）只有一个挂 `FestivalScene` 的根物体，没有主场景才有的东西。改了节日场景、改名或挪动以后跑一次。

## 切换时的光点和声音

挥手切到你的节日时，扩散的球面两侧有一圈高光，扫过墙面、桌面时冒出金色光点。默认的光点在 `Prefabs/Classroom/FrontSparkle.prefab`，起头默认没有声音。想换成自己节日的：

1. 做一个带粒子系统（`ParticleSystem`）的预制体，放在你的节日目录里。粒子的样子随意：大小、颜色、寿命、往哪飘。材质用 URP 的粒子着色器（Universal Render Pipeline/Particles/Unlit），透明。

2. 不用管发射和先后：框架会关掉它自带的发射、改成世界空间，在球面扫到的表面点上一个一个发，并让它画在教室之上。所以"每秒发多少""形状"这些设置不起作用；"最多粒子数"起作用，默认的是 6000。

3. 打开你的节日场景，选中根物体下的 `Classroom`，在 `Festival Classroom` 组件上把预制体拖进 **Front Effect**；起头的声音（一个 `AudioClip`）拖进 **Start Clip**。

工具重放教室时会保留这两项。在 Editor 里从主场景挥手切到你的节日就能看到。

## 调切换效果和挥手的参数

切换效果和挥手判断的参数各在一份设置资产里，在 Project 窗口选中就能在 Inspector 里改：

| 资产 | 管什么 |
|---|---|
| `ScriptableObjects/SpreadSettings.asset` | 扩散铺满房间用多久、节奏曲线、房间范围、最长等教室上传、默认光点和数量（0 就关掉光点）、光点提前亮的距离、起头和扩散的声音、边缘高光的颜色、亮度（0 就关掉高光）、带宽、缩小比例 |
| `ScriptableObjects/WaveSettings.asset` | 挥手每下多远、多快、往回扫的时限、几下算一次、冷却、手要举多高；手型离录制的挥手最多多远（越小越严）、每一下里手型对的帧至少占多少 |

- **改了就生效**：Play 中改，扩散的参数下一次切换就用，挥手的下一帧就用。不用管超时，切换流程会按当前的时长自己算。
- **Play 中改的值退出后也保留**：试出满意的就是定下了；手滑改错了，用 Git 看改了什么、退回去。
- **工具不会覆盖**：重新生成主场景只会引用这两份资产，不会把你改的值改回默认。
- 这两份是全组共用的，改之前在群里说一声，免得两个人同时改。

## 3DGS 教室和手势数据放哪

这两样太大，不进仓库，在群里发压缩包。包里的路径都从项目根目录（有 `Assets` 文件夹的那一层）算起，解压到项目根目录就落到对的位置。两个位置 Git 都不管：不会被提交，pull 也不会覆盖。

- **3DGS 教室** `B311_splat.zip`（约 0.8 GB）：先关掉 Unity 再解压。解压后是 `Assets/FestivalSIM/GaussianSplats/B311/B311.ply` 和几个 `.meta`。打开 Unity 等它导入，第一次要等一会儿；打开 `Scenes/Festivals/Daily.unity` 能看到教室就对了。

- **节日版的教室**：圣诞版 `B311Christmas_splat.zip`（约 150 MB）、万圣版 `B311Halloween_splat.zip`（约 120 MB）、春节版 `B311SpringFestival_splat.zip`（约 160 MB）。放法同上，解压后是 `Assets/FestivalSIM/GaussianSplats/B311Christmas/` 这样的文件夹；打开 `Scenes/Festivals/Christmas.unity` 就能看到圣诞版的教室，对着它摆你的东西。节日版和日常版在同一套坐标里。每个节日有前后两张参考图，两份结果按方向拼成一份：朝蓝窗帘那头的一段来自第二张，其余来自第一张。以前发过的圣诞版是只用第一张的，换成这一版。

- **不要自己把 .ply 拖进 Unity 重新导入，也不要删 .meta**：场景按 .meta 里的编号（guid）找教室，重新导入编号会变，场景里的教室就丢了。出了新版本（例如风格化后的）会再发，整个文件夹替换。

- **手势数据** `Recordings_2026-12-08.zip`：解压后是 `Recordings/2026-12-08/`，和 `Assets` 同一层，不要放进 `Assets`（Unity 会把近 100 MB 都导入一遍）。

- **每段录制一个文件夹**，名字是"时间_动作_序号"。动作名用的是旧标签，按同目录的 `label_map.csv` 对照：`wave_left` 实际是握拳再张开，`touch_left` 是握拳左右移，`grab_left` 是手心朝上；其余和名字一致（挥手、触碰小球、捏合并保持、吹气、说话、其他干扰动作）。都是右手做的。

- **每段里的文件**（CSV 是带 BOM 的 UTF-8）：
  - `hands.csv`：每帧两只手各关节的位置（`px`～`pz`）、旋转（`rx`～`rw`）和有没有追踪到；没追踪到是 `NaN`。
  - `frames.csv`：每帧的时间、帧间隔、麦克风电平和头显的位置朝向。
  - `events.csv`：开始、结束等按键事件。
  - `meta.csv`：标签、开始时间、录制程序的版本、设备信息、各列的类型。
  - `audio.wav`：麦克风录音。

## 不要做的事

- 不要点 XRI 的项目检查（Project Validation）里改 OpenXR 设置的修复按钮：OpenXR 的设置由打包工具管，乱改会影响头显里的表现。

- 不要改 `Assets/Samples/` 里的东西（XRI 的示例）；要改先复制到 `Assets/FestivalSIM/` 里。

- 不要在 Editor 里改 `Main.unity`；要改主场景，告诉负责框架的同学。

- 不要动节日场景里的 `Classroom` 物体（见"节日场景的约定"第 5 条），只改它上面的光点和声音两项。
