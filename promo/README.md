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

发行片使用另行提供的配乐《大米嘿大米》（零度u），音频版权归原权利人所有，原始音频不随源码分发，不在代码授权范围内。自行取得配乐授权后，可用 `--beat-cut --audio <本地音频路径>` 启用按两段 132 BPM 实测重拍剪辑的时间轴。视频为 1920 × 1080、60 帧每秒。演示中的曲目、歌词、性能和文件均为测试数据。
