# 发布片制作

本目录的 Python 和 GLSL 脚本使用 GPL-3.0。Windows 端需要 Python 3.12、Edge、微软雅黑与 Bahnschrift 字体、OpenGL 3.3 和本项目的自包含版本。先在项目根目录生成控件帧和演示界面。

```powershell
python -m pip install -r .\promo\requirements.txt
Start-Process -FilePath .\bin\Portable\ORBIT.exe -ArgumentList '--check-island --frames' -WindowStyle Hidden -Wait
python .\promo\prepare.py
python .\promo\score.py
python .\promo\film.py --preview
python .\promo\film.py
```

脚本在 `artifacts/film` 生成样片、分镜表、封面和可独立混音的画面轨。默认配乐《绕行》由脚本合成，时长两分钟。带 NVIDIA 编码器时可以传入 `--encode h264_nvenc`。其他设备可使用默认的 libx264。

## 4K 发行片

本次配乐为 Gody《苹果进行曲》。原始录音和歌词不随源码分发，版权归各自权利人所有。复现发行片需要另行准备有权使用的同一版音源和按人声切分的 LRC。普通版及自行合成的配乐可使用上面的流程。

将时长约 121.49 秒的音频、同名 LRC 放到 `artifacts/film`，运行前面的依赖安装和 `prepare.py`。开启下方录制入口只会绘制应用自己的控件，不会控制当前播放器。正常构建没有此入口。

```powershell
dotnet build .\Orbit.csproj -c Release -r win-x64 --self-contained true -p:DefineConstants=PROMO_CAPTURE -p:StartupObject=Orbit.IslandFilm -o .\bin\FilmIsland
Start-Process -FilePath .\bin\FilmIsland\ORBIT.exe -ArgumentList '"artifacts\film\Gody - 苹果进行曲.lrc" artifacts\film\sing4k 苹果进行曲 Gody 121 1386 2732 60' -WindowStyle Hidden -Wait
$音源 = '.\artifacts\film\Gody - 苹果进行曲.ogg'
python .\promo\film.py --beat-cut --audio $音源 --encode hevc_nvenc --preview
python .\promo\film.py --beat-cut --audio $音源 --encode hevc_nvenc
python .\promo\exports.py
```

主时间轴以 85.6 BPM 的节拍剪辑，使用约 23.10 到 45.53 秒的连续人声演示歌词。播放位置由帧号除以 60 得出，当前句和下一句由 ORBIT 的 LRC 解析器计算，高亮按行推进。星球、唱片和频谱由代码生成，波形背景根据本地音轨计算，游戏性能与文件列表为演示数据。

母版使用半浮点合成并输出 3840 × 2160、60 fps、HEVC Main 10，需支持该编码格式的 NVIDIA 显卡。衍生版由同一母版缩小生成，`exports.py --cpu` 可以改用 libx264 压制。生成目录中的 `ORBIT-Launch-4K.mp4` 为原画，`ORBIT-Launch.mp4` 为高码率 H.264 版，`ORBIT-Launch-web.mp4` 为小体积版，`ORBIT-Island.mp4` 只演示灵动岛歌词。

在输出目录中打开 `ORBIT-Player.html` 可离线播放、切换画质和选择章节。请把这四个视频、封面和播放页放在同一目录。播放页只读取本地成片，录制和导出脚本均不上传视频。
