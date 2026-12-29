# 3DGS 工坊安全巡检

在 Unity 中走进实景重建的工坊，拍下隐患并口述原因。Windows 端通过 OpenXR 绘制双眼画面，使用 PICO 企业串流连接头显。

## 获取工程

需要 Git LFS。仓库包含 3,492,528 个高斯的 FP32 属性、三阶球谐与空间分组数据，共 21 个二进制文件，约 800 MiB。

```sh
git lfs install
git clone https://github.com/Shoreee/3DGS-LabSafetyEducation.git
cd 3DGS-LabSafetyEducation
git lfs pull
git lfs fsck
```

打开工程前，使用本机已有的 PICO Unity Integration SDK 3.4.0 恢复手柄外观。将路径换成包含 package.json 和 Assets 的 SDK 根目录。脚本需要 Python 3。

```sh
python3 Tools/restore_pico.py "/path/to/com.unity.xr.picoxr"
```

SDK 的两对手柄模型和两张贴图未随仓库分发。缺少这些文件时手柄模型不可见。串流设备仅提供通用名称时默认显示 4 Ultra，可在 LabRoom 的 Controller Model 中指定型号。

## 运行与标注

用 Unity 2022.3.17f1c1 打开仓库根目录，安装 Windows Build Support（Mono）。进入工坊菜单打开工坊一楼，场景位于 `Assets/Scenes/Workshop.unity`。选中 WorkshopLevel 所在物体，在场景视图中按住 Shift 单击表面，调整隐患椭球的范围和证据说明。

选择「工坊 → 构建 Windows 串流版本」。连接 PICO 企业串流并设置对应的 OpenXR 运行时，在 Windows 上启动生成目录中的 LabWalk.exe。

| 操作 | 手柄 |
| --- | --- |
| 进入工坊、开关取景框 | 右手 A |
| 呼出工具 | 按住左手 Y，左移选相机、上移选网格、右移选提示。松开确认，回中心松开取消 |
| 拍照 | 举起右手取景，扣右扳机 |
| 口述与提交 | 拍后自动录音。A 结束，核对字幕后再按 A 提交。右握把重说，B 重拍 |
| 校准眼高、退出 | 巡检时 B 校准，左手 X 返回入口 |

## 语音与判读

- 将 whisper.cpp 的 Windows 版 `whisper-cli.exe`、依赖 DLL 和 `ggml-small-q5_1.bin` 放在 `%LOCALAPPDATA%\JewelleryLab\Whisper`，允许 Windows 使用串流麦克风。
- 在运行程序的 Windows 用户环境中设置 `TONGJI_API_KEY`。备用的 `DEEPSEEK_API_KEY` 仅在学校接口额度耗尽时使用。密钥不要写进工程。
- 录音在本机转写。确认提交后，程序会将照片、候选标注及口述文字发送至判读服务。需要支持项目所用模型、图片输入及结构化输出的接口。

## 依赖

高斯渲染包及许可证位于 `Packages/net.kleinbeck.gaussians`。Noto Sans CJK 字体许可见 [SIL OFL](Tools/NotoSansCJK-LICENSE.txt)。PICO SDK 资源适用其自身条款。
