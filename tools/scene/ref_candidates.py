"""给 B311 的参考视角挑候选：按看到的范围打分，筛掉看不清的，留几张交人挑

只用对齐后的 COLMAP 模型（世界坐标，米）和去畸变后的帧，不用训练结果。
打分：每帧看到的三维点投到地面上，数覆盖的格子（面积）；再记视线方向深度的跨度（10% 到 90% 分位）。
可读：清晰度在同一段的前一半；过曝、死黑的像素少；低纹理（白墙、天花板）的面积不大；不朝天花板仰拍。
从覆盖最多的帧往下看，可读、并且和已选的帧位置或朝向不太近的，留下前几张。

用法：python ref_candidates.py --config b311.json --frames-dir <帧目录> --dataset <数据集> --out-dir <候选目录> [--complement <帧名>]
给了 --complement（已选定的参考视角）时挑"补另一侧"的：覆盖面积只数那一帧没覆盖到的地面格子，
朝向和那一帧差得不到 candidates.min_complement_turn_deg 的不要。
写 candidate_<名次>_<帧名>.jpg、candidates.jpg（拼图）、candidates.csv（看过的帧和没选上的原因）；结束打印 REF_CANDIDATES_DONE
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

FIELDS = ['rank', 'file', 'segment', 'coverage_m2', 'depth_span_m', 'pitch_up_deg', 'sharpness', 'segment_median_sharpness',
          'clipped_fraction', 'low_texture_fraction', 'picked', 'reason']


def seen_cells(image, xyz, cell):
    ids = image.point3d_ids[image.point3d_ids >= 0]
    seen = np.array([xyz[point_id] for point_id in ids if point_id in xyz])
    if seen.size == 0:
        return set()
    return {(int(x), int(z)) for x, z in np.floor(seen[:, [0, 2]] / cell)}


def score_images(images, points, cell, exclude=frozenset()):
    # exclude：已经被别的参考视角覆盖的地面格子，不算进覆盖面积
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
        cells = {(int(x), int(z)) for x, z in np.floor(seen[:, [0, 2]] / cell)} - exclude
        forward = rotation[2]
        scores.append({'file': image.name, 'coverage_m2': len(cells) * cell * cell,
                       'depth_span_m': float(np.percentile(depths, 90) - np.percentile(depths, 10)),
                       'pitch_up_deg': float(np.degrees(np.arcsin(np.clip(-forward[1], -1, 1)))),
                       'centre': colmap_model.camera_center(image), 'forward': forward})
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


def too_close(score, picked, distance_m, angle_deg):
    for other in picked:
        near = np.linalg.norm(score['centre'] - other['centre']) < distance_m
        turned = math.degrees(math.acos(np.clip(score['forward'] @ other['forward'], -1, 1)))
        if near and turned < angle_deg:
            return True
    return False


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
    parser.add_argument('--out-dir', required=True)
    parser.add_argument('--complement', help='已选定的参考视角的帧名：挑补它另一侧的候选')
    args = parser.parse_args()
    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['candidates']
    with open(os.path.join(args.frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = {row['file']: row for row in csv.DictReader(stream)}
    by_segment = defaultdict(list)
    for row in rows.values():
        by_segment[row['segment']].append(float(row['sharpness']))
    segment_median = {segment: float(np.median(values)) for segment, values in by_segment.items()}

    _, images, points = colmap_model.read_model(os.path.join(args.dataset, 'alignment', 'model_text'))
    exclude, chosen_forward = frozenset(), None
    if args.complement:
        chosen = [image for image in images.values() if image.name == args.complement]
        if len(chosen) != 1:
            raise RuntimeError(f'模型里没有 {args.complement}')
        xyz = {point_id: point.xyz for point_id, point in points.items()}
        exclude = frozenset(seen_cells(chosen[0], xyz, options['cell_m']))
        chosen_forward = colmap_model.qvec_to_rotmat(chosen[0].qvec)[2]
        print(f'补 {args.complement} 的另一侧：它覆盖 {len(exclude) * options["cell_m"] ** 2:.1f} 平方米，不算进别的帧')
    scores = score_images(images, points, options['cell_m'], exclude)
    picked, considered = [], []
    # 前 top_n 名里选够就停；不够时往后多看 extend_n 名
    for rank, score in enumerate(scores, start=1):
        if len(picked) >= options['count'] or rank > options['top_n'] + options['extend_n']:
            break
        row = rows[score['file']]
        clipped, low_texture = readability(os.path.join(args.dataset, 'images', score['file']), options['low_texture_edge'])
        sharp = float(row['sharpness'])
        reason = ''
        if sharp < segment_median[row['segment']]:
            reason = '清晰度在本段的后一半'
        elif clipped > options['max_clipped_fraction']:
            reason = f'过曝或死黑 {clipped:.1%}'
        elif low_texture > options['max_low_texture_fraction']:
            reason = f'低纹理 {low_texture:.0%}'
        elif score['pitch_up_deg'] > options['max_pitch_up_deg']:
            reason = f'仰拍 {score["pitch_up_deg"]:.0f} 度'
        elif too_close(score, picked, options['min_separation_m'], options['min_separation_deg']):
            reason = '和已选的一张太近'
        elif chosen_forward is not None and math.degrees(math.acos(np.clip(score['forward'] @ chosen_forward, -1, 1))) < options['min_complement_turn_deg']:
            reason = '朝向和已定的参考视角太近'
        if not reason:
            picked.append(score)
        considered.append({'rank': rank, 'file': score['file'], 'segment': row['segment'],
                           'coverage_m2': round(score['coverage_m2'], 2), 'depth_span_m': round(score['depth_span_m'], 2),
                           'pitch_up_deg': round(score['pitch_up_deg'], 1), 'sharpness': sharp,
                           'segment_median_sharpness': round(segment_median[row['segment']], 1),
                           'clipped_fraction': round(clipped, 4), 'low_texture_fraction': round(low_texture, 3),
                           'picked': not reason, 'reason': reason})

    os.makedirs(args.out_dir, exist_ok=True)
    with open(os.path.join(args.out_dir, 'candidates.csv'), 'w', encoding='utf-8-sig', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=FIELDS)
        writer.writeheader()
        writer.writerows(considered)
    tiles = []
    for order, score in enumerate(picked, start=1):
        entry = next(item for item in considered if item['file'] == score['file'])
        image = cv2.imread(os.path.join(args.dataset, 'images', score['file']))
        thumb = cv2.resize(image, (1280, round(image.shape[0] * 1280 / image.shape[1])), interpolation=cv2.INTER_AREA)
        lines = [f'#{order}  {score["file"]}', f'coverage {entry["coverage_m2"]} m2 (rank {entry["rank"]})',
                 f'depth span {entry["depth_span_m"]} m, pitch {entry["pitch_up_deg"]} deg']
        cv2.imwrite(os.path.join(args.out_dir, f'candidate_{order}_{os.path.splitext(score["file"])[0]}.jpg'),
                    label(thumb.copy(), lines), [cv2.IMWRITE_JPEG_QUALITY, 90])
        tiles.append(label(cv2.resize(thumb, (640, round(thumb.shape[0] / 2)), interpolation=cv2.INTER_AREA), [f'#{order}']))
    if tiles:
        blank = np.zeros_like(tiles[0])
        while len(tiles) % 2:
            tiles.append(blank)
        sheet = np.vstack([np.hstack(tiles[i:i + 2]) for i in range(0, len(tiles), 2)])
        cv2.imwrite(os.path.join(args.out_dir, 'candidates.jpg'), sheet, [cv2.IMWRITE_JPEG_QUALITY, 88])
    for item in considered:
        mark = '选' if item['picked'] else '  '
        print(f'{mark} 第 {item["rank"]} 名 {item["file"]}：覆盖 {item["coverage_m2"]} 平方米，深度跨度 {item["depth_span_m"]} 米，'
              f'仰角 {item["pitch_up_deg"]} 度，低纹理 {item["low_texture_fraction"]:.0%}，{item["reason"] or "可读"}')
    if len(picked) < options['count']:
        print(f'只选出 {len(picked)} 张，少于 {options["count"]} 张')
    print('REF_CANDIDATES_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
