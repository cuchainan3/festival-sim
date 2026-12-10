"""按每段的相机轨迹找摆错位置的帧，列成 image_deleter 认的名单

模型按 align_world.py 算出的变换（sim3.txt）换算成米来判断，模型本身不动。每段按帧号排好，依次：

1. 倒着放的帧（相机的"下"方向朝上）去掉：云台拍的画面不会倒；
   相机离地高度不在 trajectory.height_range_m 之内的帧去掉：手持拍摄到不了那个高度。
2. 相邻两帧的距离超过"每秒 max_speed_mps 米 × 间隔 + slack_m"算一次跳变（人走不出来），按跳变把一段切成几截。
3. 少于 min_run_frames 张的短截去掉：跳出去又跳回来的几帧；全是锚帧的不算。
4. 一截里每帧到别的段最近的相机的水平距离，中位数超过 max_isolation_m 的整截去掉：别的段都没到过那里，
   推断是认错了地方（教室里成排的桌椅到处一样，整截帧会被挪到几米外）。

用法：
    python trajectory.py clean --config b311.json --frames-dir <帧目录> --model <文本模型> --sim3 <sim3.txt>
        --output <名单> --report <json>
        名单每行一个帧名；每段去掉了几张、为什么写进 report；结束打印 TRAJECTORY_DONE
    python trajectory.py self-test
        造两段绕圈的轨迹，加上倒着的帧、高度不对的帧、跳出去的两帧、挪到远处的一整截，要正好去掉这些；
        通过时打印 TRAJECTORY_SELF_TEST_OK
"""

import argparse
import csv
import json
import math
import os
import sys
import tempfile
from collections import Counter

import numpy as np

import colmap_model


def load_sim3(path):
    # model_transformer 的变换文件：一行"比例 qw qx qy qz tx ty tz"，新坐标 = 比例 × 旋转 × 旧坐标 + 平移
    with open(path, encoding='utf-8') as stream:
        values = [float(value) for value in stream.read().split()]
    return values[0], colmap_model.qvec_to_rotmat(np.array(values[1:5])), np.array(values[5:8])


def world_centres(images, sim3):
    # 对齐后的坐标是 x 右、y 下、z 前，离地高度是 -y
    scale, rotation, translation = sim3
    return {image.name: scale * (rotation @ colmap_model.camera_center(image)) + translation for image in images.values()}


def flipped_names(images, sim3):
    # 相机的"下"方向（cam_from_world 旋转的第二行）换到对齐后的坐标，朝上（y 分量为负）的是倒着放的
    rotation = sim3[1]
    return {image.name for image in images.values() if (rotation @ colmap_model.qvec_to_rotmat(image.qvec)[1])[1] < 0}


def split_runs(items, centres, options):
    # items 按帧号排好；返回几截，每截是 items 的子列表
    runs = [[items[0]]]
    for previous, current in zip(items, items[1:]):
        gap = max(current['time'] - previous['time'], 1e-3)
        if np.linalg.norm(centres[current['file']] - centres[previous['file']]) > options['max_speed_mps'] * gap + options['slack_m']:
            runs.append([])
        runs[-1].append(current)
    return runs


def find_misplaced(rows, centres, flipped, options):
    # 返回 {帧名: 理由}；rows 是 frames.csv 的行（time 已转成数），只看模型里有的帧
    low, high = options['height_range_m']
    removed = {}
    by_segment = {}
    for row in rows:
        if row['file'] in centres:
            by_segment.setdefault(row['segment'], []).append(row)
    for segment, items in by_segment.items():
        for row in items:
            if row['file'] in flipped:
                removed[row['file']] = 'flipped'
            elif not low <= -centres[row['file']][1] <= high:
                removed[row['file']] = 'height'

    # 别的段的相机（高度合理的）在水平面上的位置，用来量一截离别的段多远
    kept = [row for items in by_segment.values() for row in items if row['file'] not in removed]
    plane = np.array([[centres[row['file']][0], centres[row['file']][2]] for row in kept])
    owner = np.array([row['segment'] for row in kept])
    for segment, items in by_segment.items():
        items = sorted((row for row in items if row['file'] not in removed), key=lambda row: row['frame'])
        if not items:
            continue
        others = plane[owner != segment]
        for run in split_runs(items, centres, options):
            if len(run) < options['min_run_frames'] and not all(row['kind'] != 'window' for row in run):
                for row in run:
                    removed[row['file']] = 'short'
                continue
            if not len(others):
                continue
            points = np.array([[centres[row['file']][0], centres[row['file']][2]] for row in run])
            nearest = np.sqrt(((points[:, None, :] - others[None, :, :]) ** 2).sum(axis=2)).min(axis=1)
            if np.median(nearest) > options['max_isolation_m']:
                for row in run:
                    removed[row['file']] = 'isolated'
    return removed


def load_rows(frames_dir):
    with open(os.path.join(frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = list(csv.DictReader(stream))
    for row in rows:
        row['frame'] = int(row['frame'])
        row['time'] = float(row['time'])
    return rows


def clean(args):
    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['trajectory']
    rows = load_rows(args.frames_dir)
    images = colmap_model.read_images(os.path.join(args.model, 'images.txt'))
    sim3 = load_sim3(args.sim3)
    centres = world_centres(images, sim3)
    removed = find_misplaced(rows, centres, flipped_names(images, sim3), options)
    segment_of = {row['file']: row['segment'] for row in rows}
    anchors = {row['file'] for row in rows if row['kind'] != 'window'}
    by_segment = Counter(segment_of[name] for name in removed)
    total = Counter(segment_of[name] for name in centres)
    with open(args.output, 'w', encoding='utf-8', newline='\n') as stream:
        stream.write(''.join(name + '\n' for name in sorted(removed)))
    reasons = Counter(removed.values())
    summary = (f'模型里 {len(centres)} 张，按轨迹去掉 {len(removed)} 张：倒着的 {reasons["flipped"]}、高度不对 {reasons["height"]}、'
               f'跳出去的短截 {reasons["short"]}、远离别的段 {reasons["isolated"]}；其中锚帧 {len(anchors & set(removed))} 张')
    result = {'options': options, 'model_frames': len(centres), 'removed': len(removed), 'reasons': dict(reasons),
              'anchors_removed': sorted(anchors & set(removed)),
              'per_segment': {segment: {'frames': total[segment], 'removed': by_segment.get(segment, 0)} for segment in sorted(total)},
              'summary': summary}
    with open(args.report, 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    print(summary)
    for segment in sorted(by_segment):
        print(f'{segment}：去掉 {by_segment[segment]}/{total[segment]}')


def synthetic_rows_and_centres():
    # 两段各绕一个半径 1 米的圈，1 秒一帧，相机离地 1.3 米；锚帧在第一张和最后一张
    rows, centres = [], {}
    for segment, phase in (('0001', 0.0), ('0002', 0.3)):
        for index in range(40):
            name = f'{segment}_{index:05d}.jpg'
            kind = 'start' if index == 0 else 'end' if index == 39 else 'window'
            angle = phase + index * 2 * math.pi / 40
            rows.append({'segment': segment, 'frame': index, 'time': float(index), 'kind': kind, 'file': name})
            centres[name] = np.array([math.cos(angle), -1.3, math.sin(angle)])
    expected = {'0002_00003.jpg': 'flipped'}
    centres['0001_00005.jpg'][1] = -3.0
    expected['0001_00005.jpg'] = 'height'
    for index in (12, 13):
        centres[f'0001_{index:05d}.jpg'] += np.array([6.0, 0.0, 0.0])
        expected[f'0001_{index:05d}.jpg'] = 'short'
    for index in range(20, 30):
        centres[f'0002_{index:05d}.jpg'] += np.array([0.0, 0.0, -7.0])
        expected[f'0002_{index:05d}.jpg'] = 'isolated'
    return rows, centres, expected


def self_test():
    options = {'height_range_m': [0.5, 2.5], 'max_speed_mps': 2.0, 'slack_m': 0.3, 'min_run_frames': 4, 'max_isolation_m': 1.5}
    rows, centres, expected = synthetic_rows_and_centres()
    removed = find_misplaced(rows, centres, {'0002_00003.jpg'}, options)
    if removed != expected:
        extra = {name: reason for name, reason in removed.items() if expected.get(name) != reason}
        missing = {name: reason for name, reason in expected.items() if removed.get(name) != reason}
        raise AssertionError(f'多去掉的 {extra}，漏掉的 {missing}')

    # sim3 的读法；倒着的判断：绕前方转半圈的相机算倒着，正着的不算
    with tempfile.TemporaryDirectory() as directory:
        path = os.path.join(directory, 'sim3.txt')
        with open(path, 'w', encoding='utf-8') as stream:
            stream.write('2 1 0 0 0 0 0 0\n')
        sim3 = load_sim3(path)
        if sim3[0] != 2 or not np.allclose(sim3[1], np.eye(3)) or not np.allclose(sim3[2], 0):
            raise AssertionError('sim3 读得不对')
    upright = colmap_model.Image(1, np.array([1.0, 0, 0, 0]), np.zeros(3), 1, 'upright.jpg', None, None)
    rolled = colmap_model.Image(2, np.array([0.0, 0, 0, 1]), np.zeros(3), 1, 'rolled.jpg', None, None)
    if flipped_names({1: upright, 2: rolled}, sim3) != {'rolled.jpg'}:
        raise AssertionError('倒着的帧判断得不对')
    print('TRAJECTORY_SELF_TEST_OK')


def main():
    parser = argparse.ArgumentParser(description='按轨迹找摆错位置的帧')
    sub = parser.add_subparsers(dest='command', required=True)
    run = sub.add_parser('clean')
    run.add_argument('--config', required=True)
    run.add_argument('--frames-dir', required=True)
    run.add_argument('--model', required=True)
    run.add_argument('--sim3', required=True)
    run.add_argument('--output', required=True)
    run.add_argument('--report', required=True)
    sub.add_parser('self-test')
    args = parser.parse_args()
    if args.command == 'self-test':
        self_test()
    else:
        clean(args)
        print('TRAJECTORY_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
