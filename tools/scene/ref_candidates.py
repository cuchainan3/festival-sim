"""给 B311 的参考视角挑候选：VR 站位三圈往外看的帧，每圈每个方向留一张最清楚的交人挑

参考视角要是玩家实际看到的视角（2026-12-10 定），所以只看 b311.json 的 vr_station.segments 里的帧（三圈依次是平视、
向下、向上）；帧还要参加了正式训练、逐帧 PSNR 不低于 candidates.min_view_psnr，参考图才和同一相机的渲染图对得上。
按水平朝向每 45 度分一格（0 度朝标志物 +Z，90 度朝 +X）。同一圈同一格里的帧相隔不到一两秒、拍的东西差不多，
差别主要是走动转身带来的模糊，所以按清晰度从高到低看，留第一张可读的：过曝、死黑的像素少，低纹理（白墙、天花板）的
面积不大，不朝天花板仰拍。

用法：python ref_candidates.py --config b311.json --frames-dir <帧目录> --dataset <数据集>
          --scores <正式结果的 view_scores.csv> --out-dir <候选目录>
写 candidate_<序号>_<帧名>.jpg、candidates.jpg（总览：每行一圈，从左到右是 8 个方向）、candidates.csv（看过的帧和没选上的
原因）；结束打印 REF_CANDIDATES_DONE
"""

import argparse
import csv
import json
import math
import os
import sys
from collections import defaultdict

import cv2
import numpy as np

import colmap_model
from image_metrics import edge_map

# 从正前方（标志物）起顺时针，每格 45 度；图上的字只能用 ASCII
DIRECTIONS = ['正前（标志物）', '右前', '右', '右后', '后', '左后', '左', '左前']
DIRECTION_LABELS = ['front', 'front-right', 'right', 'back-right', 'back', 'back-left', 'left', 'front-left']
TILE_WIDTH = 480

FIELDS = ['segment', 'direction', 'rank', 'file', 'yaw_deg', 'pitch_up_deg', 'height_m', 'psnr', 'sharpness',
          'clipped_fraction', 'low_texture_fraction', 'picked', 'reason']


def describe(image):
    # 世界坐标里 x 右、y 下、z 前；旋转矩阵的第三行是相机前方在世界里的方向
    forward = colmap_model.qvec_to_rotmat(image.qvec)[2]
    yaw = math.degrees(math.atan2(forward[0], forward[2]))
    return {'yaw_deg': yaw, 'direction': round(yaw / 45) % len(DIRECTIONS),
            'pitch_up_deg': math.degrees(math.asin(float(np.clip(-forward[1], -1, 1)))),
            'height_m': float(-colmap_model.camera_center(image)[1])}


def readability(path, low_texture_edge):
    image = cv2.imread(path)
    if image is None:
        raise RuntimeError(f'读不出 {path}')
    small = cv2.resize(image, (960, round(image.shape[0] * 960 / image.shape[1])), interpolation=cv2.INTER_AREA)
    gray = cv2.cvtColor(small, cv2.COLOR_BGR2GRAY)
    clipped = float(np.mean((gray >= 250) | (gray <= 5)))
    low_texture = float(np.mean(edge_map(small) < low_texture_edge))
    return clipped, low_texture


def label(image, lines, scale=1.0):
    for index, text in enumerate(lines):
        y = round((40 + 36 * index) * scale)
        cv2.putText(image, text, (16, y), cv2.FONT_HERSHEY_SIMPLEX, scale, (0, 0, 0), 5)
        cv2.putText(image, text, (16, y), cv2.FONT_HERSHEY_SIMPLEX, scale, (0, 255, 255), 2)
    return image


def pick(groups, options, image_dir):
    """每组按清晰度从高到低看，留第一张够格的；返回 {(段, 方向): 记录} 和看过的全部记录"""
    picked, considered = {}, []
    for (segment, direction), frames in sorted(groups.items()):
        frames.sort(key=lambda frame: frame['sharpness'], reverse=True)
        for rank, frame in enumerate(frames, start=1):
            clipped = low_texture = None
            reason = ''
            if frame['psnr'] < options['min_view_psnr']:
                reason = f'PSNR {frame["psnr"]:.1f} dB 不够'
            elif frame['pitch_up_deg'] > options['max_pitch_up_deg']:
                reason = f'仰拍 {frame["pitch_up_deg"]:.0f} 度'
            else:
                clipped, low_texture = readability(os.path.join(image_dir, frame['file']), options['low_texture_edge'])
                if clipped > options['max_clipped_fraction']:
                    reason = f'过曝或死黑 {clipped:.1%}'
                elif low_texture > options['max_low_texture_fraction']:
                    reason = f'低纹理 {low_texture:.0%}'
            entry = {'segment': segment, 'direction': DIRECTIONS[direction], 'rank': rank, 'file': frame['file'],
                     'yaw_deg': round(frame['yaw_deg'], 1), 'pitch_up_deg': round(frame['pitch_up_deg'], 1),
                     'height_m': round(frame['height_m'], 2), 'psnr': round(frame['psnr'], 2),
                     'sharpness': frame['sharpness'],
                     'clipped_fraction': '' if clipped is None else round(clipped, 4),
                     'low_texture_fraction': '' if low_texture is None else round(low_texture, 3),
                     'picked': not reason, 'reason': reason}
            considered.append(entry)
            if not reason:
                picked[(segment, direction)] = entry
                break
    return picked, considered


def write_images(picked, segments, image_dir, out_dir):
    tiles, blank = [], None
    order = 0
    for segment in segments:
        row = []
        for direction, name in enumerate(DIRECTION_LABELS):
            entry = picked.get((segment, direction))
            if entry is None:
                row.append(None)
                continue
            order += 1
            entry['order'] = order
            image = cv2.imread(os.path.join(image_dir, entry['file']))
            thumb = cv2.resize(image, (1280, round(image.shape[0] * 1280 / image.shape[1])), interpolation=cv2.INTER_AREA)
            lines = [f'#{order}  {entry["file"]}',
                     f'facing {name} (yaw {entry["yaw_deg"]:.0f} deg), pitch {entry["pitch_up_deg"]:.0f} deg',
                     f'camera height {entry["height_m"]:.2f} m, PSNR {entry["psnr"]:.1f} dB']
            cv2.imwrite(os.path.join(out_dir, f'candidate_{order}_{os.path.splitext(entry["file"])[0]}.jpg'),
                        label(thumb.copy(), lines), [cv2.IMWRITE_JPEG_QUALITY, 90])
            tile = cv2.resize(thumb, (TILE_WIDTH, round(thumb.shape[0] * TILE_WIDTH / thumb.shape[1])),
                              interpolation=cv2.INTER_AREA)
            row.append(label(tile, [f'#{order} {segment} {name}'], scale=0.6))
            blank = np.zeros_like(tile) if blank is None else blank
        tiles.append(row)
    if blank is None:
        return
    for segment, row in zip(segments, tiles):
        for index, tile in enumerate(row):
            if tile is None:
                row[index] = label(blank.copy(), [f'{segment} {DIRECTION_LABELS[index]}: none'], scale=0.6)
    sheet = np.vstack([np.hstack(row) for row in tiles])
    cv2.imwrite(os.path.join(out_dir, 'candidates.jpg'), sheet, [cv2.IMWRITE_JPEG_QUALITY, 88])


def main():
    parser = argparse.ArgumentParser(description='给 B311 的参考视角挑候选')
    parser.add_argument('--config', required=True)
    parser.add_argument('--frames-dir', required=True)
    parser.add_argument('--dataset', required=True)
    parser.add_argument('--scores', required=True, help='正式结果的 view_scores.csv（render_views.py score 写的）')
    parser.add_argument('--out-dir', required=True)
    args = parser.parse_args()
    with open(args.config, encoding='utf-8') as stream:
        config = json.load(stream)
    options = config['candidates']
    segments = config['vr_station']['segments']
    with open(os.path.join(args.frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = {row['file']: row for row in csv.DictReader(stream)}
    # 只有参加了正式训练的帧在这张表里
    with open(args.scores, encoding='utf-8') as stream:
        psnr = {row['file']: float(row['psnr']) for row in csv.DictReader(stream)}

    images = colmap_model.read_images(os.path.join(args.dataset, 'alignment', 'model_text', 'images.txt'))
    groups = defaultdict(list)
    for image in images.values():
        segment = rows[image.name]['segment']
        if segment in segments and image.name in psnr:
            frame = describe(image)
            frame.update(file=image.name, psnr=psnr[image.name], sharpness=float(rows[image.name]['sharpness']))
            groups[(segment, frame['direction'])].append(frame)
    print(f'VR 站位三段参加正式训练的帧 {sum(len(frames) for frames in groups.values())} 张')

    image_dir = os.path.join(args.dataset, 'images')
    picked, considered = pick(groups, options, image_dir)
    os.makedirs(args.out_dir, exist_ok=True)
    write_images(picked, segments, image_dir, args.out_dir)
    with open(os.path.join(args.out_dir, 'candidates.csv'), 'w', encoding='utf-8-sig', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=FIELDS + ['order'], extrasaction='ignore')
        writer.writeheader()
        writer.writerows(considered)
    for item in considered:
        mark = f'#{item["order"]:<2}' if item['picked'] else '   '
        print(f'{mark} {item["segment"]} {item["direction"]} 第 {item["rank"]} 名 {item["file"]}：清晰度 {item["sharpness"]:.0f}，'
              f'高 {item["height_m"]} 米，仰角 {item["pitch_up_deg"]} 度，PSNR {item["psnr"]} dB，{item["reason"] or "可读"}')
    for segment in segments:
        missing = [name for direction, name in enumerate(DIRECTIONS) if (segment, direction) not in picked]
        if missing:
            print(f'{segment} 这些方向没有够格的帧：' + '、'.join(missing))
    if not picked:
        print('一张候选也没有选出')
        return 1
    print(f'共 {len(picked)} 张候选')
    print('REF_CANDIDATES_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
