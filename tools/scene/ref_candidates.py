"""给 B311 的参考视角挑候选：只看 VR 站位三圈往外看的帧，按朝向分格，每格留一张看得清的交人挑

参考视角要是玩家实际看到的视角（2026-12-10 定），所以只看 b311.json 的 vr_station.segments 里的帧；
帧还要参加了正式训练、逐帧 PSNR 不低于 candidates.min_view_psnr，参考图才和同一相机的渲染图对得上。
打分：每帧看到的三维点投到地面上，数覆盖的格子（面积）；再记视线方向深度的跨度（10% 到 90% 分位）。
可读：清晰度在同一段的前一半；过曝、死黑的像素少；低纹理（白墙、天花板）的面积不大；不朝天花板仰拍。
按水平朝向每 45 度分一格（0 度朝标志物 +Z，90 度朝 +X），每格从覆盖最多的帧往下看，留第一张够格的。

用法：python ref_candidates.py --config b311.json --frames-dir <帧目录> --dataset <数据集>
          --scores <正式结果的 view_scores.csv> --out-dir <候选目录>
写 candidate_<序号>_<帧名>.jpg、candidates.jpg（拼图）、candidates.csv（看过的帧和没选上的原因）；结束打印 REF_CANDIDATES_DONE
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

# 从正前方（标志物）起顺时针，每格 45 度；缩略图上的字只能用 ASCII
DIRECTIONS = ['正前（标志物）', '右前', '右', '右后', '后', '左后', '左', '左前']
DIRECTION_LABELS = ['front', 'front-right', 'right', 'back-right', 'back', 'back-left', 'left', 'front-left']

FIELDS = ['direction', 'rank', 'file', 'segment', 'yaw_deg', 'pitch_up_deg', 'height_m', 'psnr', 'coverage_m2',
          'depth_span_m', 'sharpness', 'segment_median_sharpness', 'clipped_fraction', 'low_texture_fraction', 'picked',
          'reason']


def score_images(images, points, cell):
    xyz = {point_id: point.xyz for point_id, point in points.items()}
    scores = []
    for image in images.values():
        ids = image.point3d_ids[image.point3d_ids >= 0]
        if ids.size == 0:
            continue
        seen = np.array([xyz[point_id] for point_id in ids if point_id in xyz])
        rotation = colmap_model.qvec_to_rotmat(image.qvec)
        depths = (seen @ rotation.T + image.tvec)[:, 2]
        # 世界坐标里 x 右、y 下、z 前：地面是 x、z 平面
        cells = {(int(x), int(z)) for x, z in np.floor(seen[:, [0, 2]] / cell)}
        forward = rotation[2]
        centre = colmap_model.camera_center(image)
        yaw = math.degrees(math.atan2(forward[0], forward[2]))
        scores.append({'file': image.name, 'coverage_m2': len(cells) * cell * cell,
                       'depth_span_m': float(np.percentile(depths, 90) - np.percentile(depths, 10)),
                       'pitch_up_deg': float(np.degrees(np.arcsin(np.clip(-forward[1], -1, 1)))),
                       'yaw_deg': yaw, 'direction': round(yaw / 45) % len(DIRECTIONS), 'height_m': float(-centre[1])})
    scores.sort(key=lambda score: score['coverage_m2'], reverse=True)
    return scores


def readability(path, low_texture_edge):
    image = cv2.imread(path)
    if image is None:
        raise RuntimeError(f'读不出 {path}')
    small = cv2.resize(image, (960, round(image.shape[0] * 960 / image.shape[1])), interpolation=cv2.INTER_AREA)
    gray = cv2.cvtColor(small, cv2.COLOR_BGR2GRAY)
    clipped = float(np.mean((gray >= 250) | (gray <= 5)))
    low_texture = float(np.mean(edge_map(small) < low_texture_edge))
    return clipped, low_texture


def label(image, lines):
    for index, text in enumerate(lines):
        y = 40 + 36 * index
        cv2.putText(image, text, (16, y), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (0, 0, 0), 5)
        cv2.putText(image, text, (16, y), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (0, 255, 255), 2)
    return image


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
    station = set(config['vr_station']['segments'])
    with open(os.path.join(args.frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = {row['file']: row for row in csv.DictReader(stream)}
    by_segment = defaultdict(list)
    for row in rows.values():
        by_segment[row['segment']].append(float(row['sharpness']))
    segment_median = {segment: float(np.median(values)) for segment, values in by_segment.items()}
    # 只有参加了正式训练的帧在这张表里
    with open(args.scores, encoding='utf-8') as stream:
        psnr = {row['file']: float(row['psnr']) for row in csv.DictReader(stream)}

    _, images, points = colmap_model.read_model(os.path.join(args.dataset, 'alignment', 'model_text'))
    trained = {key: image for key, image in images.items()
               if image.name in psnr and rows[image.name]['segment'] in station}
    by_direction = defaultdict(list)
    for score in score_images(trained, points, options['cell_m']):
        by_direction[score['direction']].append(score)
    print(f'VR 站位三段参加正式训练的帧 {len(trained)} 张')

    picked, considered = [], []
    for direction, name in enumerate(DIRECTIONS):
        for rank, score in enumerate(by_direction[direction], start=1):
            row = rows[score['file']]
            sharp = float(row['sharpness'])
            clipped = low_texture = None
            reason = ''
            if psnr[score['file']] < options['min_view_psnr']:
                reason = f'PSNR {psnr[score["file"]]:.1f} dB 不够'
            elif sharp < segment_median[row['segment']]:
                reason = '清晰度在本段的后一半'
            elif score['pitch_up_deg'] > options['max_pitch_up_deg']:
                reason = f'仰拍 {score["pitch_up_deg"]:.0f} 度'
            else:
                clipped, low_texture = readability(os.path.join(args.dataset, 'images', score['file']),
                                                   options['low_texture_edge'])
                if clipped > options['max_clipped_fraction']:
                    reason = f'过曝或死黑 {clipped:.1%}'
                elif low_texture > options['max_low_texture_fraction']:
                    reason = f'低纹理 {low_texture:.0%}'
            entry = {'direction': name, 'rank': rank, 'file': score['file'], 'segment': row['segment'],
                     'yaw_deg': round(score['yaw_deg'], 1), 'pitch_up_deg': round(score['pitch_up_deg'], 1),
                     'height_m': round(score['height_m'], 2), 'psnr': round(psnr[score['file']], 2),
                     'coverage_m2': round(score['coverage_m2'], 2), 'depth_span_m': round(score['depth_span_m'], 2),
                     'sharpness': sharp, 'segment_median_sharpness': round(segment_median[row['segment']], 1),
                     'clipped_fraction': '' if clipped is None else round(clipped, 4),
                     'low_texture_fraction': '' if low_texture is None else round(low_texture, 3),
                     'picked': not reason, 'reason': reason}
            considered.append(entry)
            if not reason:
                picked.append((direction, entry))
                break

    os.makedirs(args.out_dir, exist_ok=True)
    with open(os.path.join(args.out_dir, 'candidates.csv'), 'w', encoding='utf-8-sig', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=FIELDS)
        writer.writeheader()
        writer.writerows(considered)
    tiles = []
    for order, (direction, entry) in enumerate(picked, start=1):
        image = cv2.imread(os.path.join(args.dataset, 'images', entry['file']))
        thumb = cv2.resize(image, (1280, round(image.shape[0] * 1280 / image.shape[1])), interpolation=cv2.INTER_AREA)
        lines = [f'#{order}  {entry["file"]}',
                 f'facing {DIRECTION_LABELS[direction]} (yaw {entry["yaw_deg"]:.0f} deg), pitch {entry["pitch_up_deg"]:.0f} deg',
                 f'camera height {entry["height_m"]:.2f} m, PSNR {entry["psnr"]:.1f} dB']
        cv2.imwrite(os.path.join(args.out_dir, f'candidate_{order}_{os.path.splitext(entry["file"])[0]}.jpg'),
                    label(thumb.copy(), lines), [cv2.IMWRITE_JPEG_QUALITY, 90])
        tiles.append(label(cv2.resize(thumb, (640, round(thumb.shape[0] / 2)), interpolation=cv2.INTER_AREA),
                           [f'#{order} {DIRECTION_LABELS[direction]}']))
    if tiles:
        blank = np.zeros_like(tiles[0])
        while len(tiles) % 2:
            tiles.append(blank)
        sheet = np.vstack([np.hstack(tiles[i:i + 2]) for i in range(0, len(tiles), 2)])
        cv2.imwrite(os.path.join(args.out_dir, 'candidates.jpg'), sheet, [cv2.IMWRITE_JPEG_QUALITY, 88])
    for item in considered:
        mark = '选' if item['picked'] else '  '
        print(f'{mark} {item["direction"]} 第 {item["rank"]} 名 {item["file"]}：覆盖 {item["coverage_m2"]} 平方米，'
              f'高 {item["height_m"]} 米，仰角 {item["pitch_up_deg"]} 度，PSNR {item["psnr"]} dB，{item["reason"] or "可读"}')
    missing = [name for direction, name in enumerate(DIRECTIONS) if direction not in {d for d, _ in picked}]
    if missing:
        print('这些方向没有够格的帧：' + '、'.join(missing))
    if not picked:
        print('一张候选也没有选出')
        return 1
    print('REF_CANDIDATES_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
