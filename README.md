# LiquidSlide

一款适用于 Windows x64 的下滑关机工具。拖动玻璃滑块时，模糊遮罩随手势向下展开，背景逐渐变暗。短拖松手，遮罩会弹回原位。

**[下载 LiquidSlide.exe](https://github.com/trycancry/LiquidSlide/releases/latest/download/LiquidSlide.exe)** · [所有版本](https://github.com/trycancry/LiquidSlide/releases)

## 使用

下载后直接双击，无需安装 .NET。双击会打开正式关机界面。**向下拖满可用行程的 90% 后松手，就会请求 Windows 关机。** 程序不会强制结束应用，请先保存工作。按 Esc 可退出界面。

想先体验动画，可在下载目录打开 PowerShell，运行安全预览。此模式下拖到底也不会关机。

```powershell
.\LiquidSlide.exe --preview
```

界面使用启动时主显示器的截图进行本地渲染。普通模式和预览模式下，截图只保留在内存中，不会上传，也不会实时刷新。

## 从源码构建

在 Windows x64 上安装 .NET 8 SDK，在项目根目录运行以下命令。生成的单文件包含桌面运行时、图标和编译好的着色器。

```powershell
dotnet publish .\src\LiquidSlideNet.csproj -c Release -o .\dist
Start-Process .\dist\LiquidSlide.exe -ArgumentList '--selftest' -Wait -PassThru
```

自测使用合成背景，退出码为 0 表示成功。正式模式也可以通过参数 `--run` 启动。

仅在修改 HLSL 后需要重新编译着色器。在仓库根目录执行以下命令，再重新发布。

```powershell
Add-Type -Path (Resolve-Path .\CompileShader.cs).Path
[CompileShader]::Run("$PWD\src\GlassPort.hlsl", "$PWD\src\Glass.ps")
[CompileShader]::Run("$PWD\src\EdgePort.hlsl", "$PWD\src\Edge.ps")
```

## 致谢

玻璃着色器参考了 [liquidDX11](https://github.com/poncippg-spec/liquidDX11)。详见[移植说明](src/GlassPort-NOTICE.txt)和[上游许可文件](src/liquidDX11-LICENSE.txt)。
