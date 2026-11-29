# 云教室回放下载器

一个基于 .NET 10 和 WinForms 的 Windows 桌面工具。把在 Roombox 云教室里播放过的课程加入队列，预览、命名并批量保存，也可以导入本地视频，在后台生成字幕。

![批量课程列表和预览命名界面](docs/course-queue.png)

## 功能

- **批量下载**：按播放顺序收集回放，可勾选课程、预览 10 秒并命名。下载支持暂停续传，取消会清理当前项的未完成片段。
- **后台字幕**：复用 Subtitle Edit 配置的 Purfview Faster Whisper XXL 和本地模型，生成独立 SRT，并用 FFmpeg 将字幕烧录到 MP4。烧录通过时长校验后替换原视频。
- **整理与归档**：可分别设置视频和 SRT 目录，重命名时同步修改配对文件。支持导入已有 MP4，仅处理字幕。
- **托盘运行**：收起窗口后继续处理。双击托盘图标可随时查看进度。

[查看后台转录界面](docs/subtitle-progress.png)

## 使用

1. 从 [GitHub Releases](https://github.com/XingHaiHuShen/roombox-replay-downloader/releases/latest) 下载 EXE，放入有写入权限的目录。运行环境为 Windows x64 和 .NET 10 Desktop Runtime。
2. 在 Roombox 云教室中依次播放目标回放，每节约 10～30 秒。打开下载器后，可用「重新识别」刷新列表。
3. 勾选课程，预览并命名，选择视频和 SRT 保存目录，然后点「开始勾选任务」。导入已有 MP4 后可直接点「仅处理字幕」。

回放识别适用于当前 Windows 用户在 Roombox 客户端播放后生成的标准 MP4 记录。播放地址由服务端签发，失效后需要重新播放。请仅保存有权下载的课程。

### 预览与字幕依赖

- 当前版本从 `D:\Subtitle Edit\SubtitleEdit.exe` 定位 Subtitle Edit，预览需要同目录的 `libmpv-2.dll`。使用其他安装位置时，可修改 `源码/MediaTasks.cs` 中的 `SubtitleEditExe` 后重新构建。
- 在 Subtitle Edit 中选择 Purfview Faster Whisper XXL，下载所需模型，并设置语言及后处理选项。下载器读取已有的 `Settings.json`。FFmpeg 优先从 Subtitle Edit 的 `ffmpeg` 子目录查找，其次使用 `PATH`。
- 发布包提供下载器 EXE。Subtitle Edit、FFmpeg、libmpv、语音识别引擎和模型需要另行安装。

[Subtitle Edit 语音转文字设置](https://github.com/SubtitleEdit/subtitleedit/blob/main/docs/features/speech-to-text.md)

### 本地数据

任务和目录设置保存在 EXE 同目录的 `data/`。新配置默认使用 `课程视频/` 和 `课程字幕/`。迁移时可一起移动便携目录内的任务记录和媒体，指向外部目录的保存路径会保持原位置。

## 构建与测试

在 Windows x64 安装 .NET 10 SDK，使用 PowerShell 7 从仓库根目录运行：

```powershell
& '.\源码\test.ps1'
& '.\源码\build.ps1'
```

测试需要 FFmpeg，覆盖模拟回放记录、本机 HTTP 传输、断点续传、取消、配对重命名、独立字幕目录与高 DPI 布局。构建默认在仓库根目录生成 `云教室回放下载器.exe`。程序正在运行时，可通过 `build.ps1 -OutputPath` 指定另一个位置。

更多实现和维护细节见[源码说明](源码/README.md)与[界面设计说明](源码/DESIGN.md)。

## 许可证

本项目采用 [MIT 许可证](LICENSE)。
