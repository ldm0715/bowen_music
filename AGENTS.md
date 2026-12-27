# WinUI 编译规则

从仓库根目录执行以下命令。常规编译和临时验证都必须将 WinUI 应用输出到对应目录。

| 配置 | 编译命令 | 输出根目录 |
| --- | --- | --- |
| Debug | `dotnet build Bowen.sln -c Debug` | `src/Bowen.WinUI/bin/Debug/` |
| Release | `dotnet build Bowen.sln -c Release` | `src/Bowen.WinUI/bin/Release/` |

保留 SDK 自动生成的目标框架和运行时子目录。当前可执行文件位于对应输出根目录下的 `net10.0-windows10.0.26100.0/win-x64/BowenMusic.exe`。

禁止使用 `-o`、`--output`、`--artifacts-path` 或 MSBuild 属性重定向输出。禁止指定 `-p:Platform=x64` 或自定义配置另建输出目录。若文件被占用，先解决占用问题，再在原路径重试。
