"""检查 B311 流程每一步的产物，由 run_b311.ps1、setup_colmap.ps1 在每步之后调用

用法：
    python check_b311.py frames --config b311.json --frames-dir <帧目录> [--load]
        段数、每段一张开头锚帧和一张结尾锚帧、读出的帧数和元数据相符、窗口帧数和时长相符（差不超过 1）、
        文件都在且尺寸和视频一致；清晰度分布写进 <帧目录>\\frames_check.json；
        给了 --load 时再查 load_measure.json：按当前窗口推算的载入内存不超过预算
    python check_b311.py probe --probe-dir <试跑目录> --scale 2 --output <结果 json>
        COLMAP 试跑的模型概况；变换后的相机中心是不是正好乘了比例；去畸变的目录结构和 JPEG 质量
通过时最后一行打印 CHECK_B311_OK；失败以非零退出码结束。
"""

import argparse
import csv
import json
import math
import os
import sys
from collections import defaultdict

import numpy as np

import colmap_model
from extract_frames import segment_window

# IJG 的标准亮度量化表（JPEG 规范附录 K），按质量缩放后和文件里的表比较，估出保存时的质量
STANDARD_LUMA = np.array([
    16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55,
    14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
    18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92,
    49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99])


def check_frames(args):
    from PIL import Image

    with open(args.config, encoding='utf-8') as stream:
        config = json.load(stream)
    with open(os.path.join(args.frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = list(csv.DictReader(stream))
    with open(os.path.join(args.frames_dir, 'videos.json'), encoding='utf-8') as stream:
        videos = {info['segment']: info for info in json.load(stream)['videos']}

    problems = []
    if len(videos) != config['expected_segments']:
        problems.append(f'段数 {len(videos)}，应为 {config["expected_segments"]}')
    by_segment = defaultdict(list)
    for row in rows:
        by_segment[row['segment']].append(row)
    if set(by_segment) != set(videos):
        problems.append('frames.csv 和 videos.json 的段不一致')

    segments = {}
    for segment, info in sorted(videos.items()):
        seg_rows = by_segment.get(segment, [])
        kinds = defaultdict(int)
        for row in seg_rows:
            kinds[row['kind']] += 1
        if kinds['start'] != 1 or kinds['end'] != 1:
            problems.append(f'{segment}：开头锚帧 {kinds["start"]} 张、结尾锚帧 {kinds["end"]} 张，应各 1 张')
        if info['frames_read'] != info['frames_meta']:
            problems.append(f'{segment}：读出 {info["frames_read"]} 帧，元数据写 {info["frames_meta"]} 帧')
        anchor_frames = round(config['anchor_seconds'] * info['fps'])
        window = segment_window(config, segment)
        expected = math.ceil((info['frames_read'] - 2 * anchor_frames) / info['fps'] / window)
        if abs(kinds['window'] - expected) > 1:
            problems.append(f'{segment}：窗口帧 {kinds["window"]} 张，按时长应约 {expected:.0f} 张')
        for row in seg_rows:
            path = os.path.join(args.frames_dir, row['file'])
            if not os.path.isfile(path):
                problems.append(f'缺少 {row["file"]}')
                continue
            with Image.open(path) as image:
                if image.size != (info['width'], info['height']):
                    problems.append(f'{row["file"]} 尺寸 {image.size}，视频是 {info["width"]}×{info["height"]}')
        scores = np.array([float(row['sharpness']) for row in seg_rows if row['kind'] == 'window'])
        anchors = [float(row['sharpness']) for row in seg_rows if row['kind'] != 'window']
        segments[segment] = {
            'seconds': info['seconds'], 'window_seconds': window, 'window_frames': int(kinds['window']),
            'sharpness_median': round(float(np.median(scores)), 1) if scores.size else None,
            'sharpness_p10': round(float(np.percentile(scores, 10)), 1) if scores.size else None,
            'sharpness_min': round(float(scores.min()), 1) if scores.size else None,
            'anchor_sharpness': [round(v, 1) for v in anchors]}
        print(f'{segment}：{info["seconds"]:.1f} 秒，{window} 秒一帧，窗口帧 {kinds["window"]} 张，清晰度中位数 {segments[segment]["sharpness_median"]}，'
              f'最低 {segments[segment]["sharpness_min"]}，锚帧 {segments[segment]["anchor_sharpness"]}')

    all_scores = np.array([float(row['sharpness']) for row in rows])
    result = {'frames': len(rows), 'anchors': sum(1 for row in rows if row['kind'] != 'window'),
              'sharpness_quantiles': {q: round(float(np.percentile(all_scores, q)), 1) for q in (0, 10, 25, 50, 75, 90, 100)},
              'segments': segments, 'problems': problems}
    print(f'共 {result["frames"]} 张，锚帧 {result["anchors"]} 张；清晰度分位数 {result["sharpness_quantiles"]}')

    if args.load:
        with open(os.path.join(args.frames_dir, 'load_measure.json'), encoding='utf-8') as stream:
            load = json.load(stream)
        current = load['estimates'][str(load['current_window'])]
        result['load'] = {'per_frame_mb': load['per_frame_mb'], 'frames': current['frames'], 'total_gb': current['total_gb'],
                          'budget_gb': load['budget_gb']}
        print(f'载入内存：每帧 {load["per_frame_mb"]} MB，{current["frames"]} 帧约 {current["total_gb"]} GB，预算 {load["budget_gb"]} GB')
        if not current['within_budget']:
            problems.append(f'按当前窗口推算的载入内存 {current["total_gb"]} GB 超过预算 {load["budget_gb"]} GB')

    with open(os.path.join(args.frames_dir, 'frames_check.json'), 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def estimate_jpeg_quality(path):
    from PIL import Image

    with Image.open(path) as image:
        tables = getattr(image, 'quantization', None)
        size = image.size
    if not tables:
        return None, size
    luma = np.array(tables[0])
    best, best_error = None, None
    for quality in range(1, 101):
        scale = 5000 / quality if quality < 50 else 200 - 2 * quality
        table = np.clip(np.floor((STANDARD_LUMA * scale + 50) / 100), 1, 255)
        # PIL 给的表按之字形或按行排，取两种排法里差得小的
        error = min(np.abs(np.sort(table) - np.sort(luma)).sum(), np.abs(table - luma).sum())
        if best_error is None or error < best_error:
            best, best_error = quality, error
    return best, size


def check_probe(args):
    text = os.path.join(args.probe_dir, 'text')
    scaled = os.path.join(args.probe_dir, 'scaled_text')
    summary = colmap_model.summarize(text)
    _, images, _ = colmap_model.read_model(text)
    _, scaled_images, _ = colmap_model.read_model(scaled)
    errors = []
    for image_id, image in images.items():
        before = colmap_model.camera_center(image)
        after = colmap_model.camera_center(scaled_images[image_id])
        errors.append(np.linalg.norm(after - args.scale * before) / max(np.linalg.norm(args.scale * before), 1e-9))
    max_error = float(max(errors))
    print(f'模型：{summary["registered_images"]} 张注册，{summary["points3d"]} 个三维点，'
          f'平均重投影误差 {summary["mean_reprojection_error"]} 像素；相机 {summary["cameras"]}')
    print(f'比例 {args.scale} 的变换后，相机中心的最大相对误差 {max_error:.2e}')

    undistorted = os.path.join(args.probe_dir, 'undistorted')
    layout = {
        'sparse_flat': os.path.isfile(os.path.join(undistorted, 'sparse', 'cameras.bin')),
        'sparse_0': os.path.isfile(os.path.join(undistorted, 'sparse', '0', 'cameras.bin')),
        'images': os.path.isdir(os.path.join(undistorted, 'images')),
    }
    sample = sorted(os.listdir(os.path.join(undistorted, 'images')))[0] if layout['images'] else None
    quality, size = estimate_jpeg_quality(os.path.join(undistorted, 'images', sample)) if sample else (None, None)
    print(f'去畸变：sparse 直接放模型 {layout["sparse_flat"]}，放在 sparse\\0 {layout["sparse_0"]}；'
          f'图像 {sample} 尺寸 {size}，JPEG 质量约 {quality}')

    result = {'summary': summary, 'scale': args.scale, 'center_max_relative_error': max_error,
              'undistorted': layout, 'undistorted_sample': sample, 'undistorted_size': size, 'undistorted_jpeg_quality': quality}
    with open(args.output, 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    if summary['registered_images'] < 3:
        raise RuntimeError('注册的图像少于 3 张')
    if max_error > 1e-6:
        raise RuntimeError('变换文件的格式和预想的不一样：相机中心没有正好乘上比例')


def main():
    parser = argparse.ArgumentParser(description='检查 B311 流程的产物')
    sub = parser.add_subparsers(dest='command', required=True)
    frames = sub.add_parser('frames')
    frames.add_argument('--config', required=True)
    frames.add_argument('--frames-dir', required=True)
    frames.add_argument('--load', action='store_true')
    probe = sub.add_parser('probe')
    probe.add_argument('--probe-dir', required=True)
    probe.add_argument('--scale', type=float, required=True)
    probe.add_argument('--output', required=True)
    args = parser.parse_args()
    if args.command == 'frames':
        check_frames(args)
    else:
        check_probe(args)
    print('CHECK_B311_OK')
    return 0


if __name__ == '__main__':
    sys.exit(main())
