"""从已校验的原画生成 H.264 通用版、平台小体积版和歌词片段。无需重新录制 UI。"""
from pathlib import Path
import subprocess, argparse, shutil
import imageio_ffmpeg

folder=Path(__file__).resolve().parents[1]/'artifacts/film'
ff=imageio_ffmpeg.get_ffmpeg_exe()
src=folder/'ORBIT-Launch-4K.mp4'
parser=argparse.ArgumentParser()
parser.add_argument('--cpu',action='store_true',help='使用 libx264 编码')
args=parser.parse_args()

def export(filename, web=False, clip=False):
    start=['-ss','23.1'] if clip else []
    options=['-t','22.433333'] if clip else []
    common=['-hide_banner','-loglevel','error','-y',*start,'-i',str(src),*options,'-map','0:v','-map','0:a',
            '-vf','scale=1920:1080:flags=lanczos+accurate_rnd+full_chroma_int:in_color_matrix=bt709:out_color_matrix=bt709,format=yuv420p',
            '-colorspace','bt709','-color_primaries','bt709','-color_trc','bt709','-color_range','tv','-g','120']
    rates=['-b:v','5600k','-maxrate','5960k','-bufsize','7200k'] if web else ['-b:v','21M','-maxrate','38M','-bufsize','48M']
    if args.cpu:codec=['-c:v','libx264','-preset','medium','-crf','14',*rates]
    else:codec=['-c:v','h264_nvenc','-profile:v','high','-preset','p6','-rc','vbr','-cq','13','-rc-lookahead','24','-bf','3','-spatial-aq','1',*rates]
    audio=['-c:a','aac','-b:a','320k','-af','afade=in:d=0.08,afade=out:st=22.29:d=0.14'] if clip else ['-c:a','copy']
    out=folder/filename
    subprocess.run([ff,*common,*codec,*audio,'-movflags','+faststart',str(out)],check=True)
    print(out.name,out.stat().st_size,flush=True)
    if web and out.stat().st_size>=100000000:raise ValueError('附件超过平台限额')

if __name__=='__main__':
    export('ORBIT-Island.mp4',clip=True)
    export('ORBIT-Launch-web.mp4',web=True)
    export('ORBIT-Launch.mp4')
    shutil.copyfile(Path(__file__).with_name('player.html'),folder/'ORBIT-Player.html')
