# SOLIDWORKS 卸载助手 2.1

[下载 SolidWorks-Uninstaller.exe](https://github.com/lizhengyuan001221-hash/SolidWorks-Uninstaller/releases/download/v2.1.0/SolidWorks-Uninstaller.exe) · [查看版本说明与校验值](https://github.com/lizhengyuan001221-hash/SolidWorks-Uninstaller/releases/tag/v2.1.0)

下载后双击 EXE。Windows 会在启动时申请管理员权限。拒绝授权或授权失败时，助手不会打开。已具备管理员权限时，Windows 可能直接打开窗口。适用于安装了 .NET Framework 4.8 的 64 位 Windows 10 / 11。可单独复制 EXE 使用。程序未使用代码签名证书。

![助手首页](./preview.png)

## 使用顺序

1. 先保存工作，关闭 SOLIDWORKS，备份图纸、模板和 Toolbox 数据。需要转移单机许可证时，请先按厂商说明停用许可证。
2. 点击“启动官方卸载”。请在 SOLIDWORKS 安装管理程序中确认卸载，完成后关闭官方窗口。若已打开官方窗口，点击“等待当前卸载完成”即可。安装了多个版本时，从助手启动卸载会依次打开各版本的官方入口。
3. 助手会等待当前 Windows 会话里的 sldIM.exe 进程全部退出，留出进程切换和 Windows 更新安装列表的时间。确认主程序不再登记后，助手自动扫描残余。取消、报错或要求重启都会暂停。重启后再次打开助手即可继续。已卸载主程序时，首页直接提供“扫描卸载残余”。
4. 在结果中核对目录和注册表项。仍在 Windows 登记的配套组件会优先卸载。如需删除文档、Toolbox 数据或许可服务，分别进入“文档”和“服务”勾选。删除许可服务可能影响其他电脑。选中目录中的全部文件会永久删除。
5. 点击“清理所选残余”并确认。助手先导出要处理的注册表项，再处理剩余组件和已选项目，随后复查。默认打开 Windows 磁盘清理，清理类别由你在系统窗口确认。底部可打开注册表编辑器进行复核。

## 范围与记录

首页检查 Windows 卸载登记。优先使用已登记的 SOLIDWORKS 安装管理程序。仅有主程序 MSI 登记时使用 Windows Installer 交互卸载。官方入口损坏时可打开系统的“已安装的应用”处理。

扫描覆盖本地固定磁盘的常见安装和 Toolbox 目录、当前用户和公共文档的指定子目录、应用数据、开始菜单、专用注册表树、部分文件关联及已知许可服务。自定义安装路径、其他用户的配置、未登记组件和任意位置的个人工程文件可能不在清单里。程序不会因共享注册表项中某个值包含产品名而整键删除。

“记录与备份”打开 `%LocalAppData%\SWCleanup\Reports`。每次清理单独保存记录、注册表导出文件和键名对照表。备份只覆盖助手处理前仍存在的所选键，不包括官方卸载程序已移除的内容，也不能恢复文件、服务或软件安装。

## 源码

用 Windows PowerShell 运行 `.\build.ps1` 重新编译。界面使用 Window.xaml 和 Desktop.cs，卸载与清理逻辑在 Cleanup.cs。WorkflowTests.cs 为独立模拟测试，使用模拟入口检查流程顺序。

运行模拟测试不会调用实际卸载程序（本程序开发含ai生成内容）。

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /platform:x64 /out:WorkflowTests.exe /reference:System.ServiceProcess.dll Cleanup.cs WorkflowTests.cs
if ($LASTEXITCODE -eq 0) { .\WorkflowTests.exe }
```
