# DeskDecor

轻量的 Windows 桌面快捷入口工具。把软件快捷方式、文件和文件夹集中放入透明分组框，支持整组移动、调整大小和拖动排序，以便携 EXE 方式运行。

## 下载与使用

1. 在 [Releases](https://github.com/z1225037649-cmd/DeskDecor/releases) 下载 `DeskDecor-portable-x64.zip`。
2. 完整解压到普通用户可写入的文件夹（例如桌面上新建的 `DeskDecor` 文件夹），再双击 `DeskDecor.exe`。无需安装或管理员权限。
3. 通过系统托盘菜单打开 DeskDecor 管理窗口、显示或隐藏桌面分组，以及启用可选功能。

每个新目录首次启动时，只导入当前用户桌面和公共桌面第一层的文件、快捷方式和文件夹；文件夹仅作为入口，不扫描内部内容。后续启动读取当前 EXE 旁的配置。发布包不包含开发者的个人快捷方式、配置或日志。

若 Windows 提示“打开文件—安全警告”，确认压缩包来自本项目后，可在解压前右键 ZIP →“属性”→勾选“解除锁定”→“应用”，再解压到新文件夹。已经解压的副本需要对 `DeskDecor.exe` 单独解除锁定。程序目前没有数字签名；外部下载或传输软件可能重新添加互联网标记，本地打包检查通过不代表所有接收电脑都不会提示。

## 功能

- 透明分组框，可选深色分组底板（0–80%），在浅色壁纸上也看得清。图标大小 16–48 逻辑像素，随显示器 DPI 缩放，并按显示尺寸直接向系统读取图标。名称可显示一行、两行或隐藏，文字带细黑色轮廓及阴影。可选隐藏快捷方式箭头。
- 快捷方式引用的图标或目标文件更新后会刷新显示；自定义图标文件丢失或损坏时尝试使用目标图标，文件暂时被占用后可自动重试。
- 整组拖动、自由缩放；拖到屏幕左上边界时保持入口间距。分组移动或缩放中断（丢失鼠标捕获或隐藏分组）时保存当前布局并结束手势；入口排序仍在松开鼠标后提交。可锁定分组位置，防止误拖；可选单击打开入口。
- 支持多个独立分组。鼠标悬停只高亮分组，点击分组或在管理窗口中选择才会切换当前分组。右键分组可重命名、新建、自动排列、锁定或删除分组；删除分组时入口会移到另一个分组。
- 从资源管理器把文件、文件夹或快捷方式拖到某个分组，或拖到管理窗口的列表中即可添加；已在其他分组中的入口会移到这个分组。右键入口可打开、打开所在文件夹、原地重命名、移动到其他分组或移除入口（保留原文件）。
- 收起和展开分组内容，双击标题原地改名。空分组会提示“把文件拖到这里”。
- 按分组所在显示器的 DPI 缩放布局；更改缩放或断开显示器后，将分组和入口恢复到可见屏幕。
- 管理窗口随系统缩放自动布局，支持按名称或路径搜索（可搜索全部分组）、重命名、移动和移除入口，并调整图标大小、名称显示、不透明度和分组底板。
- 1.2.1 减少拖动、折叠和设置操作的重复绘制；屏幕外的入口进入可见区域时才加载图标，移除入口后释放图标缓存。后台复用仍有效的桌面窗口，并保留 Explorer 重启后的恢复检查。
- 配置通过校验后的原子替换保存，保留上一份有效备份；损坏时尝试恢复，损坏内容被替换前另存为原文件名后附 `.corrupt-*.xml` 的副本，便于手动恢复。文件被占用等读取错误会阻止保存，并提示失败。
- 桌面图层显示，普通应用窗口可以覆盖组件；已针对 Wallpaper Engine 的桌面布局适配。
- 可选隐藏原生桌面图标和任务栏透明。Windows 11 XAML 任务栏使用 TranslucentTB ExplorerTAP 引擎，兼容性取决于系统及 Explorer 版本。
- 可选当前用户开机自启动，默认关闭。检测到原程序路径失效时取消；程序关闭期间移动文件夹，需要下次手动启动时才能检测。

## 配置与分享

配置在 EXE 旁边的 `DeskDecor.settings.xml` 中，保存项目路径、分组、顺序、显示器布局和外观设置，并保留有效备份。分享时直接发送 Releases 中的压缩包，不要发送自己的配置文件。

入口引用当前电脑的真实路径，并不会复制软件。其他用户应添加自己电脑上的项目。

## 更换新版

更新时，先从托盘退出正在运行的版本，再将收到的 `DeskDecor-portable-x64.zip` 完整解压到一个新的固定文件夹，运行其中的 `DeskDecor.exe`，无需联网。

从 1.2.0 开始，已移除自动寻找旧版配置、版本交接、文件迁移及旧目录清理。新目录没有自身配置时，仅导入桌面第一层项目，不再根据运行进程、上次启动记录、开机自启动路径或旧迁移记录寻找其他目录。

当前 EXE 目录已有 `DeskDecor.settings.xml` 时继续使用它；主配置缺失或损坏时仅尝试同目录的 `.bak`。若需要保留已有分组，可在退出软件后手动复制这两个配置文件。入口仍引用原路径，程序不会搬移或清理旧目录中的文件。

换目录后，需要在新位置重新开启开机自启动。旧版本遗留的 `.migration` 记录不会执行；旧目录由用户自行保留或整理。

发布下一版前提高 `AssemblyInfo.cs` 的版本号，再运行测试、构建和打包。分享包始终不包含个人配置或迁移文件。

2026-12-08 全量回归、真实 Shell 图标提取、隔离桌面界面测试、独立构建与源码包重建均已通过，本轮验证报告随测试预览包单独提供。2026-11-21 的[历史实机记录](tests/verification-status-2026-11-21.md)涵盖单屏动态缩放、系统开关、壁纸切换及 Explorer 重启；本轮为保护正在运行的实例，没有重做这些系统操作。真实多屏混合 DPI、显示器热插拔及注销后自启动仍待验证。

## 构建与许可

Windows x64 下在普通用户 PowerShell 环境依次运行 `tests/run.ps1`、`build.ps1` 和 `package.ps1`。使用 Windows 自带的 .NET Framework 编译器，构建会检查所附官方 ExplorerTAP.dll 的 SHA-256，并修正输出 EXE 的完整性标记。GitHub Actions 同样执行检查并提供便携包。

打包同时更新可直接运行的 `dist/DeskDecor-portable-x64/DeskDecor.exe`，保留该目录已有的个人配置和文件；分享用 ZIP 仍不包含这些个人内容。打包前请先从托盘正常退出这个便携副本。受限开发目录可能让新解压文件继承低完整性标记，导致托盘缺失；本地验证请使用打包生成的便携目录，或将 ZIP 解压到普通用户文件夹。

打包还会将输出目录和两个最终 ZIP 设置为 Medium integrity，并清除 ZIP 的下载标记。低完整性 ZIP 即使没有 `Zone.Identifier`，Windows 压缩文件夹接口在解压时也可能给 EXE 添加 `ZoneId=3`；仅清除根目录 EXE 的标记不足以修复这一情况。

本集成版本以 [GPL v3](LICENSE.md) 发布，包含未经修改的官方 TranslucentTB 2026.2 x64 ExplorerTAP.dll 和匹配的上游源码归档。详见 [第三方声明](THIRD-PARTY-NOTICES.md)。自动化检查不等于覆盖所有系统及壁纸组合的实际桌面测试。

下面保留详细的英文使用和技术说明，也可查看 [English documentation](README.en.md)。

Windows desktop shortcut and folder overlay. It runs as a portable executable and stores its item list and positions beside the executable in `DeskDecor.settings.xml`.

## Build

Run `build.ps1` in PowerShell. The build uses the Windows .NET Framework C# compiler, targets x64, and embeds the official ExplorerTAP 2026.2 DLL from `vendor/TranslucentTB-2026.2-x64`. The script checks the DLL hash before compilation.

## Use

- Double-click `DeskDecor.exe` to show the desktop items. Running it again while it is already running opens the DeskDecor window.
- Right-click the tray icon to open DeskDecor, add a file or folder, show or hide the desktop groups, lock group positions, toggle system options, or exit. Double-click the tray icon to open DeskDecor.
- Double-click an item to open its target, or enable "单击打开入口" to open with one click. Items are arranged inside independent transparent group frames.
- Drag any empty area inside the frame to move the whole group, unless "锁定分组位置" is on. A locked layout still opens, renames and moves entries through menus, but ignores group moves, resizing and drag sorting.
- Drag the lower-right grip to resize the group; changing its width reflows items inside the frame.
- Drag an item past the Windows drag threshold to start sorting. A translucent copy follows the pointer and a line marks the insertion point. Other items stay still until you release the left button; then the item is inserted once and intervening items shift. Drop in trailing empty space to append. Drop outside the frame, press Escape, or right-click to cancel. Losing mouse capture also cancels without saving.
- Items have no card background. Groups are transparent by default; "分组底板" adds a dark rounded fill (0–80%) behind each group for light or busy wallpaper. Icon size is adjustable from 16 to 48 logical pixels and scales with monitor DPI; icons are requested from the shell at the displayed pixel size instead of resampling the system large icon. "名称显示" shows one line, two lines or no labels; the grid spacing follows the icon size and label mode. "隐藏快捷方式箭头" draws a shortcut's target icon without the arrow overlay. White labels and header text use a fine black outline and shadow for readability on both light and dark wallpaper.
- The frame has subtle rounded edges. Hovering a group highlights only that group: its border brightens and it shows the entry count, the collapse button and, when unlocked, the resize corner. Hovering never changes the current group; clicking a group, dropping onto it or choosing it in the management window does. Labels use Microsoft YaHei UI with ellipsis; hovering an item shows its full name and path.
- Layout uses consistent padding and centered columns, retaining each group's saved item order and frame position. Desktop metadata (`desktop.ini`, `Thumbs.db`) is omitted from the overlay and the management list without deleting the source files or existing saved entries. An empty group shows "把文件拖到这里".
- Right-click an entry to open it, open its folder (a shortcut selects its target), rename it in place, move it to another group or remove it. Right-click a group to rename it, create a group, auto-arrange it, lock positions or delete it.
- The management window lays itself out for the current DPI. Search matches names and full paths in the current group or, with "全部分组", in every group. Files dropped on the list are added to the current group. The list has shell icons, a context menu, F2 to rename, Delete to remove and Enter to open.
- Use the "显示桌面分组" option in the management window or tray menu to show or hide the overlay manually.
- Layout scales to the group monitor's DPI and restores off-screen groups after a display change. Settings use verified atomic saves with recovery from the last valid backup. Damaged contents are preserved with `.corrupt-*.xml` appended to the original filename before replacement; temporary access failures stop the save.
- Click the frame's upper-right "收起" button to hide its contents, leaving a small draggable header. Click "展开" to restore the contents. Expanded size, position, order, and collapsed state are saved. The hidden area passes mouse input through to the desktop.
- Double-click the upper-left group title, right-click the group and select "重命名分组", or use "重命名" in the management window. Edit directly over the title without a dialog; Enter or clicking elsewhere saves, and Escape cancels. An empty name restores "快捷入口". Chinese IME candidate input is respected. Choosing rename from the management window hides it and starts editing at the desktop title. Custom names are saved beside the EXE and persist when collapsed or restarted.
- Drag one or more files, shortcuts, or folders from Explorer onto a group to add entries. The border highlights and the header says "松开添加" while a drop is accepted. Dropping on a collapsed header adds entries and expands it. An entry already saved in another group moves to the target group; one already in the target group only shows "已在此分组中". Original files are never moved or copied.
- Right-click an icon and choose "移除入口（保留原文件）" to remove only its saved entry. An empty group stays empty across restarts.
- Toggle "开机自启动" in the management window or tray menu. It defaults off and uses only the current user's `Software\Microsoft\Windows\CurrentVersion\Run\DeskDecor` value with the quoted current EXE path. Turning it off removes that value. Startup checks remove a registration that points to a different location; a two-second check while running also removes it if the original EXE path disappears. A tray notification and settings text explain that autostart was disabled because the location changed. It stays off until explicitly enabled again. When the app is closed, movement is detected the next time the user manually launches it; no background helper is installed.
- The transparent popup is owned by the Windows desktop and positioned immediately above it, so regular application windows cover it. It never uses TopMost and does not activate when clicked or dragged.
- Toggle taskbar transparency and native desktop icon visibility from the tray menu or settings window. Taskbar changes are restored when the app exits, including abnormal process exit via ExplorerTAP's process watcher. Taskbar effects are applied per toggle or taskbar recreation event; background refresh does not reapply them or broadcast theme changes.
- Keep the EXE in a writable folder so it can save `DeskDecor.settings.xml` alongside itself.

On first run, existing entries from the user and public Desktop folders are shown. Items are references to their original paths; files are not copied or moved. The initialized empty-list marker prevents removed entries from being imported again.

The EXE uses the Windows .NET Framework installed with Windows. It is a portable x64 app with an embedded native XAML engine; first use extracts the hash-checked engine and its notices into `DeskDecor.runtime/ExplorerTAP-2026.2-x64/` beside the EXE. Keep this folder while it runs. No installation or administrator rights are required. The XAML engine stays loaded in Explorer until Explorer exits; it restores the original taskbar appearance when DeskDecor stops.

## Taskbar compatibility

Windows 11 XAML taskbars use the embedded TranslucentTB ExplorerTAP API v4. `BackgroundFill` is set to a SolidColor brush with zero alpha and the background border is hidden. The original fills are restored when disabled. Connection runs on a background MTA thread, so the settings window stays responsive. The legacy AccentPolicy path is used only for older taskbars. Neither path changes Windows transparency or accent-color registry settings.

The overlay remains a top-level layered popup. The visible window containing `SHELLDLL_DefView` is its owner (`GWLP_HWNDPARENT`), not its child-window parent. In the tested Wallpaper Engine layout this owner is `Progman`, containing both the desktop icon view and a child WorkerW with `WPELiveWallpaper`. This avoids composing a layered cross-process child inside Explorer. Hidden top-level WorkerW notification windows are excluded. The popup is placed immediately above its desktop owner and below ordinary apps; a stable refresh does not rewrite the z-order. Native caption/frame styles are cleared, and layered bitmap positions use virtual-screen coordinates.

The inline title input is independent of the desktop surface, so keyboard activation cannot raise the desktop's owned-window chain over applications. Layer repair also lowers an accidentally raised desktop owner and explicitly clears a stale TopMost state. `SWP_NOOWNERZORDER` prevents surface placement from promoting the owner.

Reference: [TranslucentTB TaskbarAttributeWorker](https://github.com/TranslucentTB/TranslucentTB/blob/release/TranslucentTB/taskbar/taskbarattributeworker.cpp) uses a separate TaskbarService/XAML Diagnostics implementation for XAML taskbars; an AccentPolicy call returning success is not proof of visible transparency.

Run `powershell -ExecutionPolicy Bypass -File tests\run.ps1` for the taskbar and desktop-refresh regression checks. They compile production DesktopFeatures against fake Windows/XAML boundaries, verifying routing, restore, refresh idempotency, and rejection of hidden WorkerW hosts. They do not change Explorer or system preferences. Actual engine connections and failures are recorded in `DeskDecor.debug.log`. Normal startup no longer writes a full-screen PNG or enumerates windows for diagnostic dumps.

The same runner checks delayed reorder commits, batch-import normalization and duplicate handling, preservation of original files when removing entries, collapsed geometry/XML persistence, and startup enable/disable against a fake registry boundary. Startup tests do not enable real autostart.

`tests/SurfaceInspector.cs` is an optional developer-only DWM thumbnail viewer. It previews the actual compositor surface without moving or activating the overlay. A visible preview confirms rendered content, but is not a full-desktop screenshot or proof of interaction through Wallpaper Engine.

See THIRD-PARTY-NOTICES.md and LICENSE.md for the included engine and GPL v3 source/distribution terms.
