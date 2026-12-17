"""检查 B311 流程每一步的产物，由 run_b311.ps1、setup_colmap.ps1 在每步之后调用

用法：
    python check_b311.py frames --config b311.json --frames-dir <帧目录> [--load]
        段数、每段一张开头锚帧和一张结尾锚帧、读出的帧数和元数据相符、窗口帧数和时长相符（差不超过 1）、
        文件都在且尺寸和视频一致；清晰度分布写进 <帧目录>\\frames_check.json；
        给了 --load 时再查 load_measure.json：按当前窗口推算的载入内存不超过预算
    python check_b311.py probe --probe-dir <试跑目录> --scale 2 --output <结果 json>
        COLMAP 试跑的模型概况；变换后的相机中心是不是正好乘了比例；去畸变的目录结构和 JPEG 质量
    python check_b311.py sfm --config b311.json --frames-dir <帧目录> --colmap-dir <建模目录>
        在建模目录的 text 子目录里挑注册最多的模型；注册比例、各段都在这个模型里、倒着放的帧不超过上限
        （误差只记录，过滤和平差后再查）；结果写 <建模目录>\\sfm_check.json，chosen 是挑中的模型子目录
    python check_b311.py weak --config b311.json --model <文本模型> --output <名单>
        列出三维点观测少于 min_image_observations 的帧（位置约束不住），写成 image_deleter 认的名单
    python check_b311.py refine --config b311.json --frames-dir <帧目录> --model <文本模型> --colmap-dir <建模目录>
        按轨迹去掉摆错的帧、过滤、平差、去掉弱帧之后：可用的帧不少于 min_usable_ratio、各段和全部锚帧都在、
        平均重投影误差、剩下的帧观测够多；写 refine_check.json
    python check_b311.py align --config b311.json --frames-dir <帧目录> --alignment-dir <数据集>\\alignment
        按 alignment.json 查对齐的判据；再读套过变换的模型（model_text），核对锚帧确实落在原点附近、离地高度对得上
    python check_b311.py dataset --dataset <数据集> --gs-dir <3DGS 工作副本> --expected <注册数> [--images <图片目录>]
        在 3DGS 工作副本里用 readColmapSceneInfo 读 images_2，相机数等于注册数；images_2 和 images 张数相同、尺寸是一半；
        给了 --images（删帧后的数据集）时只读这个目录的图片、核对相机数，读的时候 3DGS 顺带写出 points3D.ply
    python check_b311.py prune --config b311.json --prune-dir <打分目录> --before <删帧前的文本模型> --after <删帧后的文本模型>
        按训练结果去掉的帧不超过 max_removed_ratio；删帧后的模型正好少了名单里的帧
    python check_b311.py views --config b311.json --scores <view_scores.csv>
        逐帧 PSNR 的平均不低于 train.min_mean_view_psnr
    python check_b311.py review --config b311.json --review-dir <复核目录> --dataset <数据集>
        环视图张数齐、尺寸和训练图一样、每张近黑的像素不超过 max_dark_fraction（相机落到墙外或地下时会大片空白），总览在
    python check_b311.py ref --config b311.json --ref-dir <参考视角目录> --dataset <数据集> [--frame <帧名>]
        四个文件齐、帧是 reference.frame 那张；原图和数据集里的一样，渲染图和 images_2 同尺寸，
        两者的边缘相关不低于 min_edge_corr，且和 ref_camera.json 里记的相符
    python check_b311.py regs-ref --config b311.json --ref-dir <regs_ref> --view-dir <refs\\b311\\view> --dataset <数据集>
            --checkpoint <日常版检查点> [--frame <帧名>]
        风格化用的参考视角（make_ref_view.py frame 的输出）：三个文件齐、帧是 --frame（默认 reference.frame）那张、宽高等于训练尺寸
        （images_2 按 stylize.resolution 缩小）、检查点没换过；ref_view.png 和导出参考视角时的渲染图边缘相关达标
    python check_b311.py painting --config b311.json --painting <参考图> --photo <ref_photo.jpg> --ref-dir <regs_ref>
            --out-dir <本次运行的 ref_input> [--reviewed]
        组员的参考图（align_painting.py 对齐后的）：尺寸是照片的整数分之一；缩到训练尺寸后和照片之间没有整体平移，
        分块平移里对得上号的块（响应不低于 min_tile_response）也没有；轮廓和照片的边缘相关低于提示线时
        写叠图并失败，除非加了 --reviewed（你看过叠图、同意）。通过时把缩好的图写成 <out-dir>\\painting.png
    python check_b311.py stylize --config b311.json --styled-ply <风格化的 .ply> --daily-ply <日常版的 .ply>
            --painting <ref_input\\painting.png> --daily-ref <日常版的参考视角渲染> --styled-ref <风格化后的参考视角渲染>
            --daily-depth <日常版的 ring_depth.npz> --styled-depth <风格化后的 ring_depth.npz> --output <结果 json> [--gain-report-only]
        高斯数增长不超过上限；参考视角上风格化后比风格化前更接近参考图；环视图相机下的深度和日常版一致。
        --gain-report-only 用于拼好的结果：参考视角里有一部分取自另一份、本来就不照这张参考图，PSNR 只记不判（两份各自复核时已判过）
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


def load_rows(frames_dir):
    with open(os.path.join(frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        return list(csv.DictReader(stream))


def flipped_frames(images):
    # 云台让画面不歪也不倒，所有相机的"下"方向应当大致相同；和多数帧的平均方向相反的帧是倒着放进模型的
    downs = {image.name: colmap_model.qvec_to_rotmat(image.qvec)[1] for image in images.values()}
    mean = np.mean(list(downs.values()), axis=0)
    return sorted(name for name, down in downs.items() if down @ mean < 0)


def check_sfm(args):
    with open(args.config, encoding='utf-8') as stream:
        config = json.load(stream)
    limits = config['sfm_checks']
    rows = load_rows(args.frames_dir)
    segment_of = {row['file']: row['segment'] for row in rows}
    text_root = os.path.join(args.colmap_dir, 'text')
    models = {}
    for name in sorted(os.listdir(text_root)):
        _, images, points = colmap_model.read_model(os.path.join(text_root, name))
        models[name] = (images, points)
        print(f'模型 {name}：注册 {len(images)} 张，三维点 {len(points)} 个')
    if not models:
        raise RuntimeError('没有建出模型')
    chosen = max(models, key=lambda name: len(models[name][0]))
    summary = colmap_model.summarize(os.path.join(text_root, chosen))
    images = models[chosen][0]
    total = defaultdict(int)
    for row in rows:
        total[row['segment']] += 1
    registered = defaultdict(int)
    for image in images.values():
        registered[segment_of[image.name]] += 1
    anchors_in = sum(1 for image in images.values()
                     if any(row['file'] == image.name and row['kind'] != 'window' for row in rows))
    ratio = len(images) / len(rows)
    camera = next(iter(summary['cameras'].values()))
    fx, fy = camera['params'][0], camera['params'][1]
    flipped = flipped_frames(images)
    flipped_by_segment = defaultdict(int)
    for name in flipped:
        flipped_by_segment[segment_of[name]] += 1
    per_segment = {segment: {'registered': registered.get(segment, 0), 'frames': total[segment],
                             'flipped': flipped_by_segment.get(segment, 0)} for segment in sorted(total)}
    for segment, counts in per_segment.items():
        print(f'{segment}：{counts["registered"]}/{counts["frames"]}，倒着的 {counts["flipped"]}')
    problems = []
    if ratio < limits['min_registered_ratio']:
        problems.append(f'注册比例 {ratio:.3f} 低于 {limits["min_registered_ratio"]}')
    missing = [segment for segment, counts in per_segment.items() if counts['registered'] == 0]
    if missing:
        problems.append('这些段不在挑中的模型里：' + '、'.join(missing))
    if len(flipped) > limits['max_flipped_frames']:
        problems.append(f'倒着放进模型的帧 {len(flipped)} 张，上限 {limits["max_flipped_frames"]} 张')
    text = (f'模型 {chosen}：注册 {len(images)}/{len(rows)}（{ratio:.1%}），锚帧 {anchors_in}/48，倒着的帧 {len(flipped)}，'
            f'三维点 {summary["points3d"]}，平均重投影误差 {summary["mean_reprojection_error"]} 像素，fx/fy {fx / fy:.4f}')
    print(text)
    result = {'chosen': chosen, 'models': {name: len(value[0]) for name, value in models.items()}, 'registered': len(images),
              'frames': len(rows), 'ratio': round(ratio, 4), 'anchors_registered': anchors_in, 'model': summary,
              'fx_over_fy': round(fx / fy, 4), 'flipped': flipped, 'per_segment': per_segment, 'summary': text,
              'problems': problems}
    with open(os.path.join(args.colmap_dir, 'sfm_check.json'), 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def check_align(args):
    with open(args.config, encoding='utf-8') as stream:
        config = json.load(stream)
    limits = config['align']
    with open(os.path.join(args.alignment_dir, 'alignment.json'), encoding='utf-8') as stream:
        record = json.load(stream)
    problems = []
    if record['up_floor_angle_deg'] > limits['max_up_floor_angle_deg']:
        problems.append(f'竖直方向和地面法线夹角 {record["up_floor_angle_deg"]} 度')
    if record['right_tilt_deg']['p90'] > limits['max_right_tilt_p90_deg']:
        problems.append(f'相机右方偏离水平面的 90 分位 {record["right_tilt_deg"]["p90"]} 度')
    low, high = limits['anchor_height_range_m']
    heights = record['anchor_height_m']
    if heights['min'] < low or heights['max'] > high:
        problems.append(f'锚帧相机离地 {heights["min"]}～{heights["max"]} 米，不在 {low}～{high} 米')
    tolerance = limits['side_evidence_tolerance']
    expected_low, expected_high = limits['expected_anchor_height_m']
    median_height = record['side_evidence']['anchor_height_median_m']
    if not expected_low * (1 - tolerance) <= median_height <= expected_high * (1 + tolerance):
        problems.append(f'旁证：锚帧离地中位数 {median_height} 米，和推断的 {expected_low}～{expected_high} 米相差超过 {tolerance:.0%}')

    # 套过变换的模型里，锚帧应当在记号前方持机偏移处、离地高度和算的一样；核对 COLMAP 按预想的方式套了变换
    rows = load_rows(args.frames_dir)
    anchors = {row['file'] for row in rows if row['kind'] != 'window'}
    _, images, _ = colmap_model.read_model(os.path.join(args.alignment_dir, 'model_text'))
    centres = np.array([colmap_model.camera_center(image) for image in images.values() if image.name in anchors])
    median = np.median(centres, axis=0)
    expected = np.array([0.0, -median_height, limits['hold_offset_m']])
    offset = float(np.linalg.norm(median - expected))
    if offset > 0.05:
        problems.append(f'套过变换的模型里锚帧中位数在 {np.round(median, 3).tolist()}，应在 {expected.tolist()} 附近（差 {offset:.3f} 米）')
    summary = (f'比例 {record["scale"]:.5f}，地面夹角 {record["up_floor_angle_deg"]} 度，右方倾斜 90 分位 {record["right_tilt_deg"]["p90"]} 度，'
               f'锚帧离地 {heights["min"]}～{heights["max"]} 米（中位数 {median_height}），'
               f'桌面层 {record["scale_source"]["desk_layer_points"]} 个点、高度是锚帧的 {record["scale_source"]["desk_to_anchor_height_ratio"]}，'
               f'套用后锚帧偏差 {offset:.3f} 米')
    print(summary)
    with open(os.path.join(args.alignment_dir, 'align_check.json'), 'w', encoding='utf-8') as stream:
        json.dump({'summary': summary, 'anchor_median_after_transform': np.round(median, 4).tolist(), 'problems': problems},
                  stream, ensure_ascii=False, indent=1)
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def check_dataset(args):
    from PIL import Image

    sys.path.insert(0, args.gs_dir)
    from scene.dataset_readers import readColmapSceneInfo

    if args.images:
        # 删帧后的数据集只有 sparse\0，图片用原数据集的 images_2：3DGS 把 -i 的完整路径原样拿来用
        info = readColmapSceneInfo(args.dataset, args.images, False)
        count = len(info.train_cameras)
        print(f'3DGS 读出 {count} 个相机，{len(info.point_cloud.points)} 个初始点（图片在 {args.images}）')
        if count != args.expected:
            raise RuntimeError(f'3DGS 读出 {count} 个相机，应是 {args.expected} 个')
        return
    info = readColmapSceneInfo(args.dataset, 'images_2', False)
    cameras = info.train_cameras
    full = sorted(os.listdir(os.path.join(args.dataset, 'images')))
    half = sorted(os.listdir(os.path.join(args.dataset, 'images_2')))
    with Image.open(os.path.join(args.dataset, 'images', full[0])) as image:
        full_size = image.size
    with Image.open(os.path.join(args.dataset, 'images_2', half[0])) as image:
        half_size = image.size
    print(f'3DGS 读出 {len(cameras)} 个相机，{len(info.point_cloud.points)} 个初始点；images {len(full)} 张 {full_size}，'
          f'images_2 {len(half)} 张 {half_size}')
    problems = []
    if len(cameras) != args.expected:
        problems.append(f'3DGS 读出 {len(cameras)} 个相机，注册的是 {args.expected} 张')
    if full != half:
        problems.append('images 和 images_2 的文件名不一致')
    if half_size != (full_size[0] // 2, full_size[1] // 2):
        problems.append(f'images_2 的尺寸 {half_size} 不是 {full_size} 的一半')
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def observation_counts(images):
    return {image.name: int((image.point3d_ids >= 0).sum()) for image in images.values()}


def check_weak(args):
    with open(args.config, encoding='utf-8') as stream:
        limit = json.load(stream)['sfm_checks']['min_image_observations']
    _, images, _ = colmap_model.read_model(args.model)
    weak = sorted(name for name, count in observation_counts(images).items() if count < limit)
    with open(args.output, 'w', encoding='utf-8', newline='\n') as stream:
        stream.write(''.join(name + '\n' for name in weak))
    print(f'三维点观测少于 {limit} 个的帧 {len(weak)} 张')


def check_refine(args):
    with open(args.config, encoding='utf-8') as stream:
        limits = json.load(stream)['sfm_checks']
    rows = load_rows(args.frames_dir)
    summary = colmap_model.summarize(args.model)
    _, images, points = colmap_model.read_model(args.model)
    counts = observation_counts(images)
    names = {image.name for image in images.values()}
    segments = sorted({row['segment'] for row in rows})
    missing = [segment for segment in segments if not any(row['segment'] == segment and row['file'] in names for row in rows)]
    anchors = [row['file'] for row in rows if row['kind'] != 'window']
    anchors_missing = [name for name in anchors if name not in names]
    errors = np.array([point.error for point in points.values()])
    ratio = len(images) / len(rows)
    weak = [name for name, count in counts.items() if count < limits['min_image_observations']]
    problems = []
    if ratio < limits['min_usable_ratio']:
        problems.append(f'可用的帧 {len(images)}/{len(rows)}（{ratio:.1%}）低于 {limits["min_usable_ratio"]:.0%}')
    if missing:
        problems.append('这些段一张都不剩：' + '、'.join(missing))
    if anchors_missing:
        problems.append('这些锚帧不在模型里：' + '、'.join(anchors_missing))
    if summary['mean_reprojection_error'] > limits['max_mean_reprojection_error']:
        problems.append(f'平均重投影误差 {summary["mean_reprojection_error"]} 超过 {limits["max_mean_reprojection_error"]} 像素')
    if weak:
        problems.append(f'还有 {len(weak)} 张帧观测少于 {limits["min_image_observations"]} 个')
    camera = next(iter(summary['cameras'].values()))
    text = (f'可用 {len(images)}/{len(rows)}（{ratio:.1%}），锚帧 {len(anchors) - len(anchors_missing)}/{len(anchors)}，'
            f'三维点 {summary["points3d"]}，重投影误差平均 {summary["mean_reprojection_error"]}、中位数 {np.median(errors):.3f}、'
            f'99 分位 {np.percentile(errors, 99):.3f} 像素，每帧观测中位数 {int(np.median(list(counts.values())))}，'
            f'fx/fy {camera["params"][0] / camera["params"][1]:.4f}')
    print(text)
    result = {'registered': len(images), 'frames': len(rows), 'ratio': round(ratio, 4), 'model': summary,
              'error_median': round(float(np.median(errors)), 4), 'error_p99': round(float(np.percentile(errors, 99)), 4),
              'summary': text, 'problems': problems}
    with open(os.path.join(args.colmap_dir, 'refine_check.json'), 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def read_view_scores(path):
    with open(path, encoding='utf-8') as stream:
        return [dict(row, psnr=float(row['psnr'])) for row in csv.DictReader(stream)]


def check_prune(args):
    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['prune']
    with open(os.path.join(args.prune_dir, 'misplaced_views.txt'), encoding='utf-8') as stream:
        misplaced = {line.strip() for line in stream if line.strip()}
    scores = read_view_scores(os.path.join(args.prune_dir, 'view_scores.csv'))
    before = {image.name for image in colmap_model.read_images(os.path.join(args.before, 'images.txt')).values()}
    after = {image.name for image in colmap_model.read_images(os.path.join(args.after, 'images.txt')).values()}
    by_segment = defaultdict(int)
    for name in misplaced:
        by_segment[name.split('_')[0]] += 1
    print(f'打分 {len(scores)} 张，去掉 {len(misplaced)} 张（{len(misplaced) / len(before):.1%}），剩 {len(after)} 张；'
          '各段去掉：' + '，'.join(f'{segment} {count}' for segment, count in sorted(by_segment.items())))
    problems = []
    if {row['file'] for row in scores} != before:
        problems.append('打分的帧和删帧前的模型对不上')
    if not misplaced <= before:
        problems.append('名单里有模型里没有的帧')
    if len(misplaced) > options['max_removed_ratio'] * len(before):
        problems.append(f'去掉 {len(misplaced)} 张，超过 {options["max_removed_ratio"]:.0%}')
    if after != before - misplaced:
        problems.append(f'删帧后的模型有 {len(after)} 张，应是 {len(before - misplaced)} 张，且不含名单里的帧')
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def check_views(args):
    with open(args.config, encoding='utf-8') as stream:
        config = json.load(stream)
    minimum = config['train']['min_mean_view_psnr']
    low = config['prune']['min_view_psnr']
    values = np.array([row['psnr'] for row in read_view_scores(args.scores)])
    print(f'{len(values)} 张：逐帧 PSNR 平均 {values.mean():.2f} dB（门槛 {minimum}），中位数 {np.median(values):.2f} dB，'
          f'10 分位 {np.percentile(values, 10):.2f} dB；低于 {low} dB 的 {int((values < low).sum())} 张')
    if values.mean() < minimum:
        raise RuntimeError(f'逐帧 PSNR 平均 {values.mean():.2f} dB 低于 {minimum} dB')


def check_review(args):
    import cv2

    from render_views import ring_name

    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['review']
    sample = sorted(name for name in os.listdir(os.path.join(args.dataset, 'images_2')) if name.lower().endswith('.jpg'))[0]
    expected = cv2.imread(os.path.join(args.dataset, 'images_2', sample), cv2.IMREAD_GRAYSCALE).shape
    problems = []
    dark = {}
    for pitch in options['pitches_deg']:
        for yaw in range(0, 360, int(options['yaw_step_deg'])):
            name = ring_name(yaw, int(pitch))
            image = cv2.imread(os.path.join(args.review_dir, name), cv2.IMREAD_GRAYSCALE)
            if image is None:
                problems.append(f'缺 {name}')
                continue
            if image.shape != expected:
                problems.append(f'{name} 的尺寸 {image.shape} 和训练图 {expected} 不一样')
            dark[name] = float((image <= options['dark_level']).mean())
            if dark[name] > options['max_dark_fraction']:
                problems.append(f'{name} 近黑的像素占 {dark[name]:.0%}')
    if not os.path.isfile(os.path.join(args.review_dir, 'ring_overview.jpg')):
        problems.append('缺总览 ring_overview.jpg')
    if dark:
        worst = max(dark, key=dark.get)
        print(f'环视图 {len(dark)} 张；近黑像素的比例平均 {np.mean(list(dark.values())):.1%}，最多 {dark[worst]:.1%}（{worst}）')
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def check_ref(args):
    import filecmp

    import cv2

    import image_metrics

    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['reference']
    names = ['ref_photo.jpg', 'ref_render.png', 'ref_camera.json', 'ref_check.png']
    missing = [name for name in names if not os.path.isfile(os.path.join(args.ref_dir, name))]
    if missing:
        raise RuntimeError('缺 ' + '、'.join(missing))
    with open(os.path.join(args.ref_dir, 'ref_camera.json'), encoding='utf-8') as stream:
        info = json.load(stream)
    frame = info['frame']
    expected = args.frame or options['frame']
    problems = []
    if frame != expected:
        problems.append(f'导出的是 {frame}，要的是 {expected}')
    if not filecmp.cmp(os.path.join(args.ref_dir, 'ref_photo.jpg'), os.path.join(args.dataset, 'images', frame), shallow=False):
        problems.append('ref_photo.jpg 和数据集里的原图不一样')
    half = cv2.imread(os.path.join(args.dataset, 'images_2', frame))
    render = cv2.imread(os.path.join(args.ref_dir, 'ref_render.png'))
    if render.shape != half.shape:
        problems.append(f'渲染图的尺寸 {render.shape} 和训练图 {half.shape} 不一样')
    else:
        correlation = image_metrics.correlation(image_metrics.edge_map(half), image_metrics.edge_map(render))
        print(f'参考视角 {frame}：渲染图和原图的边缘相关 {correlation:.3f}（门槛 {options["min_edge_corr"]}）')
        if correlation < options['min_edge_corr']:
            problems.append(f'边缘相关 {correlation:.3f} 低于 {options["min_edge_corr"]}')
        if abs(correlation - info['edge_correlation']) > 1e-3:
            problems.append(f'ref_camera.json 里记的边缘相关 {info["edge_correlation"]} 和重算的 {correlation:.4f} 不一样')
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def report(problems):
    if problems:
        for problem in problems:
            print('问题：' + problem)
        raise RuntimeError(f'{len(problems)} 个问题')


def check_regs_ref(args):
    import cv2

    import image_metrics

    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)
    names = ['ref_view.pth', 'ref_view.png', 'ref_view.json']
    missing = [name for name in names if not os.path.isfile(os.path.join(args.ref_dir, name))]
    if missing:
        raise RuntimeError('缺 ' + '、'.join(missing))
    with open(os.path.join(args.ref_dir, 'ref_view.json'), encoding='utf-8') as stream:
        info = json.load(stream)
    problems = []
    frame = args.frame or options['reference']['frame']
    if info['frame'] != frame:
        problems.append(f'参考视角是 {info["frame"]}，要的是 {frame}')
    resolution = int(options['stylize']['resolution'])
    if info['resolution'] != resolution:
        problems.append(f'参考视角按 -r {info["resolution"]} 建的，b311.json 里是 {resolution}')
    half = cv2.imread(os.path.join(args.dataset, 'images_2', frame))
    expected = (round(half.shape[1] / resolution), round(half.shape[0] / resolution))
    if (info['width'], info['height']) != expected:
        problems.append(f'参考相机 {info["width"]}×{info["height"]}，训练尺寸是 {expected[0]}×{expected[1]}')
    stat = os.stat(args.checkpoint)
    if (os.path.normcase(info['checkpoint']) != os.path.normcase(os.path.abspath(args.checkpoint))
            or info['checkpoint_size'] != stat.st_size or info['checkpoint_mtime'] != int(stat.st_mtime)):
        problems.append('参考视角不是用现在的日常版检查点建的')
    view = cv2.imread(os.path.join(args.ref_dir, 'ref_view.png'))
    if (view.shape[1], view.shape[0]) != (info['width'], info['height']):
        problems.append(f'ref_view.png 是 {view.shape[1]}×{view.shape[0]}，和记录的宽高不一样')
    else:
        render = cv2.imread(os.path.join(args.view_dir, 'ref_render.png'))
        if render.shape != view.shape:
            render = cv2.resize(render, (view.shape[1], view.shape[0]), interpolation=cv2.INTER_AREA)
        correlation = image_metrics.correlation(image_metrics.edge_map(view), image_metrics.edge_map(render))
        floor = options['stylize']['min_regs_ref_edge_corr']
        print(f'参考视角 {info["width"]}×{info["height"]}；和导出时的渲染图边缘相关 {correlation:.3f}（门槛 {floor}）')
        if correlation < floor:
            problems.append(f'和导出时的渲染图边缘相关 {correlation:.3f} 低于 {floor}')
    report(problems)


def check_painting(args):
    import cv2

    import image_metrics

    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['stylize']
    with open(os.path.join(args.ref_dir, 'ref_view.json'), encoding='utf-8') as stream:
        size = json.load(stream)
    width, height = size['width'], size['height']
    painting = cv2.imread(args.painting, cv2.IMREAD_COLOR)
    photo = cv2.imread(args.photo, cv2.IMREAD_COLOR)
    if painting is None:
        raise RuntimeError(f'读不出参考图：{args.painting}')
    full_width, full_height = photo.shape[1], photo.shape[0]
    painted_width, painted_height = painting.shape[1], painting.shape[0]

    # 只认照片的整数分之一：画布换成 16:9 再裁切或补边，宽高比只差不到 1%，但整幅画会错开十几个像素
    divisors = [k for k in range(1, 5)
                if abs(painted_width - full_width / k) <= 1 and abs(painted_height - full_height / k) <= 1]
    print(f'参考图 {painted_width}×{painted_height}；照片 {full_width}×{full_height}；训练尺寸 {width}×{height}')
    if not divisors:
        raise RuntimeError(f'参考图的尺寸 {painted_width}×{painted_height} 不是照片 {full_width}×{full_height} 的整数分之一，'
                           '可能被裁切、补边或拉伸过，先问清楚再用')

    small = cv2.resize(painting, (width, height), interpolation=cv2.INTER_AREA)
    photo_small = cv2.resize(photo, (width, height), interpolation=cv2.INTER_AREA)
    painting_edges = image_metrics.edge_map(small)
    photo_edges = image_metrics.edge_map(photo_small)
    # 相位相关求平移：整体一次，再分块各一次（整体拉伸时左右两边错开的方向不同，整体平移看不全）
    shift_x, shift_y, _ = image_metrics.phase_shift(photo_edges, painting_edges)
    tiles = image_metrics.tile_shifts(photo_edges, painting_edges)
    counted = [(row, col, dx, dy) for row, col, dx, dy, response in tiles if response >= options['min_tile_response']]
    worst = max(counted, key=lambda item: math.hypot(item[2], item[3])) if counted else None
    correlation = image_metrics.correlation(painting_edges, photo_edges)
    result = {'painting': os.path.abspath(args.painting), 'size': [painted_width, painted_height],
              'shift_px': [round(shift_x, 2), round(shift_y, 2)],
              'tiles': [{'row': row, 'col': col, 'dx': round(dx, 2), 'dy': round(dy, 2), 'response': round(response, 3)}
                        for row, col, dx, dy, response in tiles],
              'edge_correlation': round(correlation, 4), 'reviewed': bool(args.reviewed)}
    os.makedirs(args.out_dir, exist_ok=True)
    with open(os.path.join(args.out_dir, 'painting_check.json'), 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=2)
    overlay = np.zeros_like(small)
    overlay[:, :, 2] = image_metrics.normalized_edges(painting_edges)
    overlay[:, :, 1] = image_metrics.normalized_edges(photo_edges)
    cv2.imwrite(os.path.join(args.out_dir, 'painting_edges.png'), overlay)
    cv2.imwrite(os.path.join(args.out_dir, 'painting_overlay.png'), cv2.addWeighted(small, 0.5, photo_small, 0.5, 0))
    print(f'整体平移：横 {shift_x:.2f}、竖 {shift_y:.2f} 像素（上限 {options["max_shift_px"]}）；'
          f'轮廓和照片的边缘相关 {correlation:.3f}（提示线 {options["min_painting_edge_corr"]}）')
    print('分块平移：' + '；'.join(f'({dx:+.1f},{dy:+.1f} 响应 {response:.2f})' for _, _, dx, dy, response in tiles))

    problems = []
    if math.hypot(shift_x, shift_y) > options['max_shift_px']:
        problems.append(f'参考图相对照片整体挪了 ({shift_x:.1f}, {shift_y:.1f}) 像素')
    if worst and math.hypot(worst[2], worst[3]) > options['max_tile_shift_px']:
        # 那一块的边缘叠图放大两倍（红是参考图、绿是照片）：画上新加的纹理、重画的电线也会把分块平移带偏，看了才知道是不是真挪了
        # 分块和 image_metrics.tile_shifts 的默认分法一样（3 行 4 列）
        tile_h, tile_w = overlay.shape[0] // 3, overlay.shape[1] // 4
        y0, x0 = worst[0] * tile_h, worst[1] * tile_w
        tile_name = f'painting_tile_{worst[0] + 1}_{worst[1] + 1}.png'
        cv2.imwrite(os.path.join(args.out_dir, tile_name), cv2.resize(
            overlay[y0:y0 + tile_h, x0:x0 + tile_w], (tile_w * 2, tile_h * 2), interpolation=cv2.INTER_NEAREST))
        message = (f'第 {worst[0] + 1} 行第 {worst[1] + 1} 块挪了 ({worst[2]:.1f}, {worst[3]:.1f}) 像素'
                   f'（上限 {options["max_tile_shift_px"]}，{len(counted)} 块参与）；叠图 {tile_name}')
        if args.reviewed:
            print(message + '；看过叠图，轮廓对得上，照用')
        else:
            problems.append(message + '；看过轮廓对得上就加 -PaintingReviewed 重跑')
    if correlation < options['min_painting_edge_corr'] and not args.reviewed:
        problems.append(f'轮廓和照片的边缘相关 {correlation:.3f} 低于提示线 {options["min_painting_edge_corr"]}：'
                        f'可能形状或位置改得多，也可能只是装饰画得多；看 {args.out_dir} 里的 painting_edges.png'
                        '（红是参考图的边缘、绿是照片的），没问题就加 -PaintingReviewed 重跑')
    report(problems)
    cv2.imwrite(os.path.join(args.out_dir, 'painting.png'), small)


def ply_vertex_count(path):
    with open(path, 'rb') as stream:
        for line in stream:
            text = line.decode('ascii', errors='replace').strip()
            if text.startswith('element vertex'):
                return int(text.split()[-1])
            if text == 'end_header':
                break
    raise RuntimeError(f'{path} 的表头里没有 element vertex')


def check_stylize(args):
    import cv2

    from render_views import psnr

    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['stylize']
    problems = []
    styled, daily = ply_vertex_count(args.styled_ply), ply_vertex_count(args.daily_ply)
    growth = styled / daily
    print(f'高斯数 {daily} → {styled}（{growth:.3f} 倍，上限 {options["max_gaussian_growth"]}）')
    if growth > options['max_gaussian_growth']:
        problems.append(f'高斯数涨到 {growth:.2f} 倍，超过上限 {options["max_gaussian_growth"]}')

    # 参考视角：风格化后和风格化前（日常版）各和参考图比，前者要明显更接近
    painting = cv2.imread(args.painting)
    daily_ref, styled_ref = cv2.imread(args.daily_ref), cv2.imread(args.styled_ref)
    size = (daily_ref.shape[1], daily_ref.shape[0])
    if (painting.shape[1], painting.shape[0]) != size:
        painting = cv2.resize(painting, size, interpolation=cv2.INTER_AREA)
    before, after = psnr(painting, daily_ref), psnr(painting, styled_ref)
    if args.gain_report_only:
        # 拼好的结果：参考视角里属于另一份的那部分本来就不照这张参考图，只记下、不判
        print(f'参考视角和参考图的 PSNR：风格化前 {before:.2f} dB，风格化后 {after:.2f} dB（拼好的结果只记不判）')
    else:
        print(f'参考视角和参考图的 PSNR：风格化前 {before:.2f} dB，风格化后 {after:.2f} dB（至少高 {options["min_ref_gain_db"]} dB）')
        if after - before < options['min_ref_gain_db']:
            problems.append(f'参考视角上只比风格化前高 {after - before:.2f} dB')

    # 几何：环视图相机下的深度，日常版有深度（> 0.1 米）的像素上算相对误差
    daily_depth, styled_depth = np.load(args.daily_depth), np.load(args.styled_depth)
    errors = []
    per_view = {}
    for name in daily_depth.files:
        if name not in styled_depth.files:
            problems.append(f'风格化后的深度缺 {name}')
            continue
        before_depth = daily_depth[name].astype(np.float32)
        after_depth = styled_depth[name].astype(np.float32)
        valid = before_depth > 0.1
        relative = np.abs(after_depth[valid] - before_depth[valid]) / before_depth[valid]
        per_view[name] = round(float(np.median(relative)), 5)
        errors.append(relative)
    relative = np.concatenate(errors)
    median, p90 = float(np.median(relative)), float(np.percentile(relative, 90))
    print(f'深度的相对误差：中位数 {median:.4f}（上限 {options["max_depth_rel_median"]}），'
          f'90 分位 {p90:.4f}（上限 {options["max_depth_rel_p90"]}）；{len(per_view)} 张')
    if median > options['max_depth_rel_median'] or p90 > options['max_depth_rel_p90']:
        problems.append('风格化后的深度和日常版差得多，几何可能变了')

    with open(args.output, 'w', encoding='utf-8') as stream:
        json.dump({'gaussians': {'daily': daily, 'styled': styled, 'growth': round(growth, 4)},
                   'ref_psnr_db': {'before': round(before, 3), 'after': round(after, 3)},
                   'depth_relative_error': {'median': round(median, 5), 'p90': round(p90, 5), 'per_view_median': per_view}},
                  stream, ensure_ascii=False, indent=2)
    report(problems)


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
    sfm = sub.add_parser('sfm')
    sfm.add_argument('--config', required=True)
    sfm.add_argument('--frames-dir', required=True)
    sfm.add_argument('--colmap-dir', required=True)
    weak = sub.add_parser('weak')
    weak.add_argument('--config', required=True)
    weak.add_argument('--model', required=True)
    weak.add_argument('--output', required=True)
    refine = sub.add_parser('refine')
    refine.add_argument('--config', required=True)
    refine.add_argument('--frames-dir', required=True)
    refine.add_argument('--model', required=True)
    refine.add_argument('--colmap-dir', required=True)
    align = sub.add_parser('align')
    align.add_argument('--config', required=True)
    align.add_argument('--frames-dir', required=True)
    align.add_argument('--alignment-dir', required=True)
    dataset = sub.add_parser('dataset')
    dataset.add_argument('--dataset', required=True)
    dataset.add_argument('--gs-dir', required=True)
    dataset.add_argument('--expected', type=int, required=True)
    dataset.add_argument('--images', help='图片目录的完整路径（删帧后的数据集用；不给时读数据集里的 images_2）')
    prune = sub.add_parser('prune')
    prune.add_argument('--config', required=True)
    prune.add_argument('--prune-dir', required=True)
    prune.add_argument('--before', required=True)
    prune.add_argument('--after', required=True)
    views = sub.add_parser('views')
    views.add_argument('--config', required=True)
    views.add_argument('--scores', required=True)
    review = sub.add_parser('review')
    review.add_argument('--config', required=True)
    review.add_argument('--review-dir', required=True)
    review.add_argument('--dataset', required=True)
    ref = sub.add_parser('ref')
    ref.add_argument('--config', required=True)
    ref.add_argument('--ref-dir', required=True)
    ref.add_argument('--dataset', required=True)
    ref.add_argument('--frame', help='参考视角的帧名（默认 b311.json 的 reference.frame；第二个参考视角给 reference.frame2）')
    regs_ref = sub.add_parser('regs-ref')
    regs_ref.add_argument('--config', required=True)
    regs_ref.add_argument('--ref-dir', required=True)
    regs_ref.add_argument('--view-dir', required=True)
    regs_ref.add_argument('--dataset', required=True)
    regs_ref.add_argument('--checkpoint', required=True)
    regs_ref.add_argument('--frame', help='参考视角的帧名（默认 reference.frame；第二个参考视角给 reference.frame2）')
    painting = sub.add_parser('painting')
    painting.add_argument('--config', required=True)
    painting.add_argument('--painting', required=True)
    painting.add_argument('--photo', required=True)
    painting.add_argument('--ref-dir', required=True)
    painting.add_argument('--out-dir', required=True)
    painting.add_argument('--reviewed', action='store_true')
    stylize = sub.add_parser('stylize')
    stylize.add_argument('--config', required=True)
    stylize.add_argument('--styled-ply', required=True)
    stylize.add_argument('--daily-ply', required=True)
    stylize.add_argument('--painting', required=True)
    stylize.add_argument('--daily-ref', required=True)
    stylize.add_argument('--styled-ref', required=True)
    stylize.add_argument('--daily-depth', required=True)
    stylize.add_argument('--styled-depth', required=True)
    stylize.add_argument('--output', required=True)
    stylize.add_argument('--gain-report-only', action='store_true')
    args = parser.parse_args()
    if args.command == 'frames':
        check_frames(args)
    elif args.command == 'probe':
        check_probe(args)
    elif args.command == 'sfm':
        check_sfm(args)
    elif args.command == 'weak':
        check_weak(args)
    elif args.command == 'refine':
        check_refine(args)
    elif args.command == 'align':
        check_align(args)
    elif args.command == 'prune':
        check_prune(args)
    elif args.command == 'views':
        check_views(args)
    elif args.command == 'review':
        check_review(args)
    elif args.command == 'ref':
        check_ref(args)
    elif args.command == 'regs-ref':
        check_regs_ref(args)
    elif args.command == 'painting':
        check_painting(args)
    elif args.command == 'stylize':
        check_stylize(args)
    else:
        check_dataset(args)
    print('CHECK_B311_OK')
    return 0


if __name__ == '__main__':
    sys.exit(main())
