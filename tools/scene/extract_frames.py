"""从 B311 的原片里挑帧，按原版 3DGS 的载入方式量每帧占多少内存，给训练准备缩小一半的图

用法：
    python extract_frames.py extract --config b311.json --raw-dir <原片目录> --out-dir <帧目录> [--workers 6]
        每段开头、结尾各挑最清楚的一帧作锚帧，中间每个窗口挑最清楚的一帧，原尺寸存 JPEG；
        写 <段号>_<帧号>.jpg、frames.csv、videos.json；结束打印 EXTRACT_FRAMES_DONE
    python extract_frames.py measure-load --config b311.json --frames-dir <帧目录> --sample-dir <临时目录> --gs-dir <3DGS 工作副本>
        取几十张帧缩成一半（模拟 images_2），照 readColmapCameras 和 loadCam 的写法载入，
        量进程私有内存的增量，推算全部帧的总量，写 <帧目录>\\load_measure.json；结束打印 MEASURE_LOAD_DONE
    python extract_frames.py half --src <图像目录> --dst <输出目录> [--quality 95] [--workers 8]
        把目录里的 JPEG 都缩成一半（宽高各取整除 2）存到输出目录，给 3DGS 的 -i images_2 用；结束打印 HALF_IMAGES_DONE
只读原片，不改动它们。
"""

import argparse
import csv
import glob
import json
import math
import os
import re
import sys
import time
from multiprocessing import Pool

import cv2
import numpy as np

from image_metrics import sharpness

FRAME_FIELDS = ['segment', 'video', 'frame', 'time', 'sharpness', 'kind', 'file']


def load_config(path):
    with open(path, encoding='utf-8') as stream:
        return json.load(stream)


def segment_window(config, segment, default=None):
    # VR 站位那几段（玩家站的地方）抽得密一些，其余段用统一的窗口；default 用来推算换一种统一窗口的情形
    station = config['vr_station']
    if segment in station['segments']:
        return station['window_seconds']
    return config['window_seconds'] if default is None else default


def write_half(src, dst, quality):
    # 宽高各整除 2，面积平均缩小；3DGS 训练用的 images_2 和量内存的样本都这样做
    image = cv2.imread(src)
    if image is None:
        raise RuntimeError(f'读不出 {src}')
    half = cv2.resize(image, (image.shape[1] // 2, image.shape[0] // 2), interpolation=cv2.INTER_AREA)
    if not cv2.imwrite(dst, half, [cv2.IMWRITE_JPEG_QUALITY, quality]):
        raise RuntimeError(f'写不出 {dst}')
    return half.shape[1], half.shape[0]


def _half_task(task):
    return write_half(*task)


def run_half(args):
    names = sorted(name for name in os.listdir(args.src) if name.lower().endswith('.jpg'))
    os.makedirs(args.dst, exist_ok=True)
    tasks = [(os.path.join(args.src, name), os.path.join(args.dst, name), args.quality) for name in names]
    with Pool(args.workers) as pool:
        sizes = set(pool.map(_half_task, tasks))
    print(f'缩了 {len(names)} 张，尺寸 {sorted(sizes)}')
    print('HALF_IMAGES_DONE')
    return 0


def list_videos(config, raw_dir):
    pattern = re.compile(config['segment_regex'])
    videos = []
    for path in sorted(glob.glob(os.path.join(raw_dir, config['video_pattern']))):
        match = pattern.search(os.path.basename(path))
        if not match:
            raise RuntimeError(f'从文件名认不出段号：{path}')
        videos.append((match.group(1), path))
    if len({segment for segment, _ in videos}) != len(videos):
        raise RuntimeError('有重复的段号')
    return videos


def extract_video(task):
    segment, path, out_dir, config = task
    started = time.time()
    capture = cv2.VideoCapture(path)
    if not capture.isOpened():
        raise RuntimeError(f'打不开视频：{path}')
    fps = capture.get(cv2.CAP_PROP_FPS)
    frames_meta = int(capture.get(cv2.CAP_PROP_FRAME_COUNT))
    anchor = int(round(config['anchor_seconds'] * fps))
    window = segment_window(config, segment)
    end_start = frames_meta - anchor
    rows = []
    # 当前分组的最佳帧：(清晰度, 帧号, 原图)；分组键是 start、end 或窗口序号
    best = {}

    def flush(key):
        score, index, image = best.pop(key)
        kind = key if isinstance(key, str) else 'window'
        name = f'{segment}_{index:05d}.jpg'
        if not cv2.imwrite(os.path.join(out_dir, name), image, [cv2.IMWRITE_JPEG_QUALITY, config['jpeg_quality']]):
            raise RuntimeError(f'写不出 {name}')
        rows.append({'segment': segment, 'video': os.path.basename(path), 'frame': index, 'time': round(index / fps, 3),
                     'sharpness': round(score, 2), 'kind': kind, 'file': name})

    index = 0
    width = height = 0
    current = None
    while True:
        ok, image = capture.read()
        if not ok:
            break
        height, width = image.shape[:2]
        small_width = config['sharpness_width']
        small = cv2.resize(cv2.cvtColor(image, cv2.COLOR_BGR2GRAY), (small_width, round(height * small_width / width)),
                           interpolation=cv2.INTER_AREA)
        score = sharpness(small)
        if index < anchor:
            key = 'start'
        elif index >= end_start:
            key = 'end'
        else:
            key = int((index - anchor) / fps // window)
        if key != current and current is not None and current in best:
            flush(current)
        current = key
        if key not in best or score > best[key][0]:
            best[key] = (score, index, image)
        index += 1
    capture.release()
    for key in list(best):
        flush(key)
    info = {'segment': segment, 'video': os.path.basename(path), 'fps': round(fps, 5), 'frames_meta': frames_meta,
            'frames_read': index, 'seconds': round(index / fps, 3), 'width': width, 'height': height,
            'kept': len(rows), 'decode_seconds': round(time.time() - started, 1)}
    return info, rows


def run_extract(args):
    config = load_config(args.config)
    videos = list_videos(config, args.raw_dir)
    if len(videos) != config['expected_segments']:
        raise RuntimeError(f'原片有 {len(videos)} 段，b311.json 写的是 {config["expected_segments"]} 段')
    os.makedirs(args.out_dir, exist_ok=True)
    # 大的先排，几个进程的结束时间更接近
    tasks = sorted(((segment, path, args.out_dir, config) for segment, path in videos),
                   key=lambda task: os.path.getsize(task[1]), reverse=True)
    started = time.time()
    infos, rows = [], []
    with Pool(args.workers) as pool:
        for info, video_rows in pool.imap_unordered(extract_video, tasks):
            infos.append(info)
            rows.extend(video_rows)
            print(f'{info["segment"]}：读 {info["frames_read"]} 帧（元数据 {info["frames_meta"]}），留 {info["kept"]} 张，'
                  f'{info["decode_seconds"]} 秒', flush=True)
    infos.sort(key=lambda info: info['segment'])
    rows.sort(key=lambda row: (row['segment'], row['frame']))
    with open(os.path.join(args.out_dir, 'frames.csv'), 'w', encoding='utf-8', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=FRAME_FIELDS)
        writer.writeheader()
        writer.writerows(rows)
    with open(os.path.join(args.out_dir, 'videos.json'), 'w', encoding='utf-8') as stream:
        json.dump({'config': config, 'wall_seconds': round(time.time() - started, 1), 'videos': infos}, stream,
                  ensure_ascii=False, indent=1)
    print(f'共 {len(rows)} 张，{len(infos)} 段，用时 {time.time() - started:.0f} 秒')
    print('EXTRACT_FRAMES_DONE')
    return 0


def private_bytes():
    # 进程的私有提交内存（任务管理器里的"提交大小"），只在 Windows 上取
    import ctypes
    from ctypes import wintypes

    class Counters(ctypes.Structure):
        _fields_ = [('cb', wintypes.DWORD), ('PageFaultCount', wintypes.DWORD),
                    ('PeakWorkingSetSize', ctypes.c_size_t), ('WorkingSetSize', ctypes.c_size_t),
                    ('QuotaPeakPagedPoolUsage', ctypes.c_size_t), ('QuotaPagedPoolUsage', ctypes.c_size_t),
                    ('QuotaPeakNonPagedPoolUsage', ctypes.c_size_t), ('QuotaNonPagedPoolUsage', ctypes.c_size_t),
                    ('PagefileUsage', ctypes.c_size_t), ('PeakPagefileUsage', ctypes.c_size_t),
                    ('PrivateUsage', ctypes.c_size_t)]

    counters = Counters()
    counters.cb = ctypes.sizeof(Counters)
    get_info = ctypes.windll.psapi.GetProcessMemoryInfo
    get_info.argtypes = [wintypes.HANDLE, ctypes.POINTER(Counters), wintypes.DWORD]
    if not get_info(ctypes.windll.kernel32.GetCurrentProcess(), ctypes.byref(counters), counters.cb):
        raise OSError('GetProcessMemoryInfo 失败')
    return counters.PrivateUsage, counters.PeakPagefileUsage


def frames_for_window(videos, config, window):
    # 其余段的窗口换成 window 时会抽出多少帧：每段两张锚帧，加中间按窗口切出的段数；VR 站位那几段不变
    total = 0
    for info in videos:
        middle = info['frames_read'] / info['fps'] - 2 * config['anchor_seconds']
        total += 2 + max(0, math.ceil(middle / segment_window(config, info['segment'], window)))
    return total


def run_measure_load(args):
    config = load_config(args.config)
    sys.path.insert(0, args.gs_dir)
    from types import SimpleNamespace

    import torch
    from PIL import Image
    from scene.dataset_readers import CameraInfo
    from utils.camera_utils import loadCam

    with open(os.path.join(args.frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = list(csv.DictReader(stream))
    with open(os.path.join(args.frames_dir, 'videos.json'), encoding='utf-8') as stream:
        videos = json.load(stream)['videos']
    count = config['load_sample_frames']
    # 均匀地从全部帧里取样，各段都有
    picked = [rows[round(i * (len(rows) - 1) / (count - 1))] for i in range(count)]
    os.makedirs(args.sample_dir, exist_ok=True)
    paths = []
    for row in picked:
        path = os.path.join(args.sample_dir, row['file'])
        write_half(os.path.join(args.frames_dir, row['file']), path, config['jpeg_quality'])
        paths.append(path)

    # 3DGS 用 -r 1 训练 images_2，读法照 readColmapCameras（Image.open）和 loadCam（data_device 为 CPU）
    load_args = SimpleNamespace(resolution=1, data_device='cpu')

    def load(index, path):
        image = Image.open(path)
        info = CameraInfo(uid=index, R=np.eye(3), T=np.zeros(3), FovY=1.0, FovX=1.0, image=image, image_path=path,
                          image_name=os.path.splitext(os.path.basename(path))[0], width=image.size[0], height=image.size[1])
        return info, loadCam(load_args, index, info, 1.0)

    # 先初始化 CUDA、载入一张，免得把 CUDA 上下文和第一次的开销算进每帧
    torch.zeros(1).cuda()
    kept = [load(0, paths[0])]
    baseline, _ = private_bytes()
    for index, path in enumerate(paths[1:], start=1):
        kept.append(load(index, path))
    after, peak = private_bytes()
    per_frame = (after - baseline) / (len(paths) - 1)
    width, height = kept[0][0].image.size
    budget = config['load_budget_gb'] * 1024 ** 3
    estimates = {}
    for window in sorted({config['window_seconds'], 0.5, 0.75, 1.0}):
        # 当前窗口用实际抽出的帧数，其余按时长推算
        frames = len(rows) if window == config['window_seconds'] else frames_for_window(videos, config, window)
        estimates[str(window)] = {'frames': frames, 'total_gb': round(per_frame * frames / 1024 ** 3, 1),
                                  'within_budget': per_frame * frames <= budget}
    result = {'sample_frames': len(paths), 'image_size': [width, height], 'per_frame_mb': round(per_frame / 1024 ** 2, 2),
              'theory_mb': round((width * height * 3 + width * height * 3 * 4) / 1024 ** 2, 2),
              'private_peak_gb': round(peak / 1024 ** 3, 2), 'current_window': config['window_seconds'],
              'current_frames': len(rows), 'budget_gb': config['load_budget_gb'], 'estimates': estimates}
    with open(os.path.join(args.frames_dir, 'load_measure.json'), 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    print(json.dumps(result, ensure_ascii=False, indent=1))
    print('MEASURE_LOAD_DONE')
    return 0


def main():
    parser = argparse.ArgumentParser(description='从 B311 的原片里挑帧，量载入内存')
    sub = parser.add_subparsers(dest='command', required=True)
    extract = sub.add_parser('extract')
    extract.add_argument('--config', required=True)
    extract.add_argument('--raw-dir', required=True)
    extract.add_argument('--out-dir', required=True)
    extract.add_argument('--workers', type=int, default=6)
    measure = sub.add_parser('measure-load')
    measure.add_argument('--config', required=True)
    measure.add_argument('--frames-dir', required=True)
    measure.add_argument('--sample-dir', required=True)
    measure.add_argument('--gs-dir', required=True)
    half = sub.add_parser('half')
    half.add_argument('--src', required=True)
    half.add_argument('--dst', required=True)
    half.add_argument('--quality', type=int, default=95)
    half.add_argument('--workers', type=int, default=8)
    args = parser.parse_args()
    if args.command == 'extract':
        return run_extract(args)
    if args.command == 'half':
        return run_half(args)
    return run_measure_load(args)


if __name__ == '__main__':
    sys.exit(main())
