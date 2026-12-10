<p align="center">
  <a href="README.md"><img alt="中文" src=".github/badges/language-zh.svg"></a>
  <a href="README_en.md"><img alt="English" src=".github/badges/language-en.svg"></a>
  <a href="CHANGELOG.md"><img alt="更新日志" src=".github/badges/changelog-zh.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/releases"><img alt="Releases" src=".github/badges/releases.svg"></a>
<!-- code-stats:start -->
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="C# 行数" src=".github/badges/code-lines-csharp.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="JSON 行数" src=".github/badges/code-lines-json.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="XML 行数" src=".github/badges/code-lines-xml.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="MSBuild script 行数" src=".github/badges/code-lines-msbuild-script.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="YAML 行数" src=".github/badges/code-lines-yaml.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="Visual Studio Solution 行数" src=".github/badges/code-lines-visual-studio-solution.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="总代码行数" src=".github/badges/code-lines-total.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="累计新增行数" src=".github/badges/code-lines-added.svg"></a>
  <a href="https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/actions/workflows/code-lines.yml"><img alt="累计删除行数" src=".github/badges/code-lines-deleted.svg"></a>
<!-- code-stats:end -->
</p>

# JmcModLib
##  0. 安装

### Mod本体安装
Steam版本直接在创意工坊订阅即可（暂未开放）

其他版本可以自行编译，或者在[📦 Releases](https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib/releases)界面下载.zip后解压到游戏安装目录下的Mods
目录下（没有就新建一个）

安装完成后的目录结构如下：

```sh
-- Slay the Spire 2
    |-- SlayTheSpire2.exe
        |-- mods
             |-- JmcModLib
```

### 存档迁移
> 当你第一次安装MOD，游戏会默认将开启Mod的存档与没开启的隔离，可以按下面的方法迁移存档：

在安装好MOD后第一次打开游戏会询问是否启用MOD，启用并再次打开游戏一次后，切换存档位置，将`%appdata%\SlayTheSpire2\steam\`下面的数字文件夹下的你对应的存档文件粘贴到该文件夹的`modded`文件夹中，以同步使用MOD前后的存档

迁移完成后的目录结构如下：

```sh
-- %appdata%\SlayTheSpire2
    |-- logs                                # 日志文件夹
    |-- steam
        |-- <steamId>
             |-- profile1
             |-- profile2
             |-- profile3
             |-- modded
                  |-- profile1
                  |-- profile2
                  |-- profile3
```
---
## 🧠 1. 简介
这个Mod主体部分来自我在逃离鸭科夫的[同名前置](https://github.com/JMC2002/JmcModLib)，主要由配置库、反射库、日志库封装、本地化库封装几个部分组成

[演示视频（B站）（还没发）]()

[Github仓库](https://github.com/JMC-Mods/SlayTheSpire2_JmcModLib)
## ⚙️ 2. 功能
- 提供融入游戏本身风格的设置界面与配置项（包括支持富文本的悬浮提示框），原生支持手柄操作
![](./pic/配置.png)
![](./pic/配置2.png)
- 只需要提供`setting_ui.json`文件，即可自动扫描构建本地化配置项
![](./pic/配置3.png)
- 子 MOD 将热键标记为支持手柄后，JML 会在启动时注册对应的 Steam 输入动作，玩家可以在 Steam 手柄布局中为它绑键。动作名称沿用该配置项的本地化文本。
![](./pic/Steam输入2.png)
![](./pic/Steam输入3.png)
- 提供一些游戏原生的预制件
![](./pic/确认框.png)
- 一个自带缓存的反射库
- 提供集中式 `Compat` 游戏版本兼容层，让 JML 与子 MOD 通过稳定接口访问已确认的版本成员差异
- 日志库封装
- 本地化库封装
- 提供零运行时依赖的多版本 DLL 分派工具链，方便子 MOD 按 STS2 版本加载不同 Runtime DLL
- 提供可选网络功能协议层，让单人功能常驻、多人消息仅在用户启用时参与联机兼容性校验，并支持安全点热应用
 

## 🔔 3. 其他
- 如果有人想使用这个Mod，可以先查看[快速上手](./docs/JML_QuickStart.md)、[API参考文档](./docs/JML_API_Reference.md)、[游戏版本兼容层](./docs/JML_Compatibility.md)、[可选网络功能](./docs/JML_OptionalNetworkFeatures.md)与[多版本 DLL 分派](./docs/JML_Dispatch.md)，配合[Demo](https://github.com/JMC-Mods/SlayTheSpire2_JmcModLibDemo)使用
- Mod目前还处于建设阶段，建议如果想要使用这个MOD，加入[Discord服务器](https://discord.gg/peRD8SUxXg)或QQ群（617674584）
- 本Mod主体部分来自[JmcModLib](https://github.com/JMC2002/JmcModLib)，使用CodeX辅助开发
- 本Mod文档、本地化文本依赖AI生成，如果你觉得哪些翻译得不好，欢迎提出建议

## 🧩 4. 兼容性与依赖
- 游戏 0.113.0 请使用 JML 1.10.0 或更高版本：修复联机加入入口变更导致的初始化中断及热键桥未安装，并适配设置悬浮提示；保留旧版游戏接口回退。
- 本Mod依赖`Newtonsoft.Json 13.0.4`与`Harmony`，前者已发布在发布菜单
- 由于游戏处于EA阶段，可能会随着游戏版本更新而失效

## 🧭 5. TODO
- 文档建设中

**如果你喜欢这个 Mod 的话，希望可以点一个star~**
