"""筛掉配错的对，再交给建模：每一步都把数据库复制一份，在副本里删掉不要的对（two_view_geometries 的行），原数据库只读

B311 的教室里成排的桌椅、显示器、地砖到处一样，画面相似配对会把不同地方的帧配在一起（2026-12-10 查过）：
留着它们，建出的模型里有的帧倒着放，有的整段挪到几米外，俯视图上出现平行重复的墙。分三步筛：

1. rotated：云台拍的画面不歪也不倒，同一处特征在两张帧里方向差不多；内点特征方向差的中位数接近 180 度的对删掉。
2. skeleton：只留同一段前后几张以内的对和锚帧两两的对，建一个"骨架"模型。每段自己的轨迹靠相邻帧连着、
   两头靠锚帧拴在记号处，不会被别处相像的画面带走，只是没有别的段帮着校正，会慢慢偏。
3. gate：其余的对（同段隔得远的、不同段之间的）拿骨架核对：两台相机在骨架里离得太远、或者这对算出的相对转角
   和骨架对不上的，删掉；有一张不在骨架最大的模型里的，也删掉（没法核对）。

用法：
    python filter_pairs.py rotated --config b311.json --database <数据库> --output <新数据库> --report <json>
    python filter_pairs.py skeleton --config b311.json --frames-dir <帧目录> --database <数据库> --output <新数据库> --report <json>
    python filter_pairs.py gate --config b311.json --frames-dir <帧目录> --database <数据库> --reference <骨架的文本模型>
        --scale <骨架每单位多少米> --output <新数据库> --report <json>
        每一步结束打印 FILTER_PAIRS_DONE；参数在 b311.json 的 colmap 一节
    python filter_pairs.py self-test
        造小数据库验证三步各自留下和删掉的对、原数据库不变；通过时打印 FILTER_PAIRS_SELF_TEST_OK
"""

import argparse
import csv
import json
import os
import shutil
import sqlite3
import sys
import tempfile
from collections import Counter
from contextlib import closing

import numpy as np

import colmap_model

# COLMAP 把一对图像的编号合成 pair_id = 小编号 × 这个数 + 大编号
MAX_IMAGE_ID = 2147483647
HISTOGRAM_BIN_DEG = 15
# two_view_geometries.config：2 是已知内参算出的本质矩阵，3 是只算了基础矩阵
CONFIG_CALIBRATED = 2
CONFIG_UNCALIBRATED = 3
# 核对本质矩阵的约定：同段相邻的对和骨架的转角差，中位数超过这个度数就报错
SEQUENTIAL_ROTATION_SANITY_DEG = 5.0


def open_read_only(database):
    return closing(sqlite3.connect(f'file:{database}?mode=ro', uri=True))


def image_names(connection):
    return {image_id: name for image_id, name in connection.execute('SELECT image_id, name FROM images')}


def split_pair(pair_id):
    return divmod(pair_id, MAX_IMAGE_ID)


def copy_without(database, output, removed_ids):
    # 复制数据库，在副本里删掉这些对；核对剩下的个数
    if os.path.abspath(database) == os.path.abspath(output):
        raise RuntimeError('输出不能是原数据库')
    if os.path.exists(output):
        raise RuntimeError(f'输出已存在：{output}')
    with open_read_only(database) as source:
        total = source.execute('SELECT COUNT(*) FROM two_view_geometries WHERE rows > 0').fetchone()[0]
    shutil.copyfile(database, output)
    with closing(sqlite3.connect(output)) as target:
        target.executemany('DELETE FROM two_view_geometries WHERE pair_id = ?', [(pair_id,) for pair_id in removed_ids])
        target.commit()
        left = target.execute('SELECT COUNT(*) FROM two_view_geometries WHERE rows > 0').fetchone()[0]
    if left != total - len(set(removed_ids)):
        raise RuntimeError(f'副本里剩 {left} 对，应剩 {total - len(set(removed_ids))} 对')
    return total, left


def write_report(report, result):
    with open(report, 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    print(result['summary'])


# ---------- rotated ----------

def keypoint_orientations(connection):
    # 6 列是 x、y 和仿射矩阵 a11 a12 a21 a22，方向取第一列的角度；4 列的旧格式第 4 列是弧度
    orientations = {}
    for image_id, rows, cols, data in connection.execute('SELECT image_id, rows, cols, data FROM keypoints'):
        if rows == 0:
            orientations[image_id] = np.zeros(0)
            continue
        keypoints = np.frombuffer(data, dtype=np.float32).reshape(rows, cols)
        if cols == 6:
            orientations[image_id] = np.degrees(np.arctan2(keypoints[:, 4], keypoints[:, 2]))
        elif cols == 4:
            orientations[image_id] = np.degrees(keypoints[:, 3])
        else:
            raise RuntimeError(f'图像 {image_id} 的特征点有 {cols} 列，读不出方向')
    return orientations


def pair_rotations(connection):
    # 每个配上的对：内点两端特征方向差（0～180 度）的中位数
    orientations = keypoint_orientations(connection)
    names = image_names(connection)
    pairs = []
    for pair_id, rows, data in connection.execute('SELECT pair_id, rows, data FROM two_view_geometries WHERE rows > 0'):
        first, second = split_pair(pair_id)
        matches = np.frombuffer(data, dtype=np.uint32).reshape(rows, 2)
        difference = orientations[first][matches[:, 0]] - orientations[second][matches[:, 1]]
        difference = np.abs((difference + 180) % 360 - 180)
        pairs.append({'pair_id': pair_id, 'names': (names[first], names[second]), 'inliers': int(rows),
                      'rotation': float(np.median(difference))})
    return pairs


def segment_of_name(name):
    # 帧名是"段号_帧号.jpg"
    return name.split('_', 1)[0]


def filter_rotated(database, output, max_rotation, report):
    with open_read_only(database) as source:
        pairs = pair_rotations(source)
    if not pairs:
        raise RuntimeError('数据库里没有配上的对')
    removed = [pair for pair in pairs if pair['rotation'] > max_rotation]
    _, left = copy_without(database, output, [pair['pair_id'] for pair in removed])
    histogram = Counter(int(pair['rotation'] // HISTOGRAM_BIN_DEG) * HISTOGRAM_BIN_DEG for pair in pairs)
    by_segments = Counter('-'.join(sorted(segment_of_name(name) for name in pair['names'])) for pair in removed)
    result = {
        'max_rotation_deg': max_rotation, 'pairs': len(pairs), 'removed': len(removed), 'kept': left,
        'histogram_deg': {str(start): count for start, count in sorted(histogram.items())},
        'removed_inliers_median': int(np.median([pair['inliers'] for pair in removed])) if removed else None,
        'removed_same_segment': sum(1 for pair in removed if segment_of_name(pair['names'][0]) == segment_of_name(pair['names'][1])),
        'removed_by_segments': dict(by_segments.most_common(30)),
        'summary': (f'配上的对 {len(pairs)} 个，方向差中位数超过 {max_rotation:g} 度的删掉 {len(removed)} 个'
                    f'（{len(removed) / len(pairs):.1%}），剩 {left} 个'),
    }
    write_report(report, result)
    return result


# ---------- skeleton / gate ----------

def load_frames(frames_dir):
    # 每张帧的段号、在本段里的序号（按帧号）、是不是锚帧
    with open(os.path.join(frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = list(csv.DictReader(stream))
    by_segment = {}
    for row in rows:
        by_segment.setdefault(row['segment'], []).append(row)
    frames = {}
    for segment, items in by_segment.items():
        for index, row in enumerate(sorted(items, key=lambda row: int(row['frame']))):
            frames[row['file']] = {'segment': segment, 'index': index, 'anchor': row['kind'] != 'window'}
    return frames


def classify(first, second, frames, overlap):
    # anchor：锚帧两两；sequential：同一段前后 overlap 张以内；其余是 loop（同段隔得远的、不同段之间的）
    a, b = frames[first], frames[second]
    if a['anchor'] and b['anchor']:
        return 'anchor'
    if a['segment'] == b['segment'] and abs(a['index'] - b['index']) <= overlap:
        return 'sequential'
    return 'loop'


def verified_pairs(connection):
    names = image_names(connection)
    for pair_id, config, f_blob, e_blob in connection.execute(
            'SELECT pair_id, config, F, E FROM two_view_geometries WHERE rows > 0'):
        first, second = split_pair(pair_id)
        yield pair_id, names[first], names[second], config, f_blob, e_blob


def filter_skeleton(database, frames_dir, output, overlap, report):
    frames = load_frames(frames_dir)
    counts = Counter()
    removed = []
    with open_read_only(database) as source:
        for pair_id, first, second, _, _, _ in verified_pairs(source):
            kind = classify(first, second, frames, overlap)
            counts[kind] += 1
            if kind == 'loop':
                removed.append(pair_id)
    _, left = copy_without(database, output, removed)
    result = {'overlap': overlap, 'kept_sequential': counts['sequential'], 'kept_anchor': counts['anchor'],
              'removed_loop': counts['loop'], 'kept': left,
              'summary': f'骨架：留同段相邻 {counts["sequential"]} 对、锚帧 {counts["anchor"]} 对，去掉其余 {counts["loop"]} 对'}
    write_report(report, result)
    return result


def angle_of(rotation):
    return float(np.degrees(np.arccos(np.clip((np.trace(rotation) - 1) / 2, -1, 1))))


def rotations_from_essential(essential):
    # 本质矩阵分解出的两个候选旋转（另一个是绕基线多转半圈的"扭曲对"）
    u, _, vt = np.linalg.svd(essential)
    if np.linalg.det(u) < 0:
        u = -u
    if np.linalg.det(vt) < 0:
        vt = -vt
    w = np.array([[0, -1, 0], [1, 0, 0], [0, 0, 1]])
    return u @ w @ vt, u @ w.T @ vt


def intrinsic_matrix(camera):
    # OPENCV、PINHOLE 的参数前四个都是 fx fy cx cy
    if camera.model not in ('OPENCV', 'PINHOLE', 'FULL_OPENCV'):
        raise RuntimeError(f'相机模型 {camera.model} 没有核对过参数顺序')
    fx, fy, cx, cy = camera.params[:4]
    return np.array([[fx, 0, cx], [0, fy, cy], [0, 0, 1]])


def essential_of(config, f_blob, e_blob, intrinsics):
    # COLMAP 存的矩阵按行排；只算了基础矩阵的，用骨架的内参换成本质矩阵；单应的不核对转角
    if config == CONFIG_CALIBRATED and e_blob:
        return np.frombuffer(e_blob, dtype=np.float64).reshape(3, 3)
    if config == CONFIG_UNCALIBRATED and f_blob:
        return intrinsics.T @ np.frombuffer(f_blob, dtype=np.float64).reshape(3, 3) @ intrinsics
    return None


def load_reference(reference):
    cameras = colmap_model.read_cameras(os.path.join(reference, 'cameras.txt'))
    if len(cameras) != 1:
        raise RuntimeError(f'骨架里有 {len(cameras)} 个相机，这里只处理共用一个相机的情况')
    poses = {}
    for image in colmap_model.read_images(os.path.join(reference, 'images.txt')).values():
        rotation = colmap_model.qvec_to_rotmat(image.qvec)
        poses[image.name] = (rotation, -rotation.T @ image.tvec)
    return intrinsic_matrix(next(iter(cameras.values()))), poses


def rotation_difference(first, second, essential, poses):
    # 这对算出的相对转角和骨架差多少度；骨架里 cam_from_world 的旋转是 R，第二张相对第一张是 R2 R1^T
    (rotation_a, _), (rotation_b, _) = poses[first], poses[second]
    relative = rotation_b @ rotation_a.T
    return min(angle_of(relative.T @ candidate) for candidate in rotations_from_essential(essential))


def check_loop_pair(first, second, essential, poses, scale, max_distance, max_rotation):
    # 返回去掉的理由，留下返回 None
    if first not in poses or second not in poses:
        return 'outside'
    if np.linalg.norm(poses[first][1] - poses[second][1]) * scale > max_distance:
        return 'distance'
    if essential is not None and rotation_difference(first, second, essential, poses) > max_rotation:
        return 'rotation'
    return None


def filter_gate(database, frames_dir, reference, scale, output, overlap, max_distance, max_rotation, report):
    frames = load_frames(frames_dir)
    intrinsics, poses = load_reference(reference)
    counts = Counter()
    removed = []
    loops_by_segment = Counter()
    kept_by_segment = Counter()
    # 同段相邻的对本来就用来建骨架，它们的转角和骨架应当几乎一样；对不上说明本质矩阵的约定和预想的不一样
    sequential_differences = []
    with open_read_only(database) as source:
        for pair_id, first, second, config, f_blob, e_blob in verified_pairs(source):
            kind = classify(first, second, frames, overlap)
            if kind != 'loop':
                counts['kept_' + kind] += 1
                essential = essential_of(config, f_blob, e_blob, intrinsics)
                if kind == 'sequential' and essential is not None and first in poses and second in poses:
                    sequential_differences.append(rotation_difference(first, second, essential, poses))
                continue
            segments = '-'.join(sorted({frames[first]['segment'], frames[second]['segment']}))
            loops_by_segment[segments] += 1
            reason = check_loop_pair(first, second, essential_of(config, f_blob, e_blob, intrinsics), poses, scale,
                                     max_distance, max_rotation)
            if reason:
                counts['removed_' + reason] += 1
                removed.append(pair_id)
            else:
                counts['kept_loop'] += 1
                kept_by_segment[segments] += 1
    if not sequential_differences:
        raise RuntimeError('没有能核对转角的同段相邻的对')
    sequential_median = float(np.median(sequential_differences))
    if sequential_median > SEQUENTIAL_ROTATION_SANITY_DEG:
        raise RuntimeError(f'同段相邻的对和骨架的转角差中位数 {sequential_median:.1f} 度，本质矩阵的约定可能和预想的不一样')
    _, left = copy_without(database, output, removed)
    outside = sorted(name for name in frames if name not in poses)
    result = {
        'overlap': overlap, 'scale_m_per_unit': scale, 'max_distance_m': max_distance, 'max_rotation_deg': max_rotation,
        'reference_frames': len(poses), 'frames_outside_reference': len(outside),
        'sequential_rotation_difference_deg': {'p50': round(sequential_median, 2),
                                               'p90': round(float(np.percentile(sequential_differences, 90)), 2)},
        'outside_by_segment': dict(sorted(Counter(frames[name]['segment'] for name in outside).items())),
        'counts': dict(counts), 'kept': left,
        'loop_kept_ratio_by_segments': {key: round(kept_by_segment[key] / total, 3)
                                        for key, total in loops_by_segment.most_common(40)},
        'summary': (f'核对：骨架里有 {len(poses)} 张帧；其余的对留下 {counts["kept_loop"]} 个，'
                    f'去掉 {counts["removed_distance"]} 个（离得太远）、{counts["removed_rotation"]} 个（转角对不上）、'
                    f'{counts["removed_outside"]} 个（有一张不在骨架里）；共剩 {left} 对'),
    }
    write_report(report, result)
    return result


# ---------- self-test ----------

def create_test_database(path, images, keypoints, geometries):
    # images：编号 -> 帧名；keypoints：编号 -> 特征点（n×6）；geometries：(小编号, 大编号) -> (内点, config, F, E)
    with closing(sqlite3.connect(path)) as connection:
        connection.execute('CREATE TABLE images (image_id INTEGER PRIMARY KEY, name TEXT)')
        connection.execute('CREATE TABLE keypoints (image_id INTEGER PRIMARY KEY, rows INTEGER, cols INTEGER, data BLOB)')
        connection.execute('CREATE TABLE two_view_geometries (pair_id INTEGER PRIMARY KEY, rows INTEGER, cols INTEGER, '
                           'data BLOB, config INTEGER, F BLOB, E BLOB)')
        for image_id, name in images.items():
            connection.execute('INSERT INTO images VALUES (?, ?)', (image_id, name))
            points = keypoints.get(image_id, np.zeros((0, 6), dtype=np.float32))
            connection.execute('INSERT INTO keypoints VALUES (?, ?, 6, ?)', (image_id, len(points), points.tobytes()))
        for (first, second), (matches, config, fundamental, essential) in geometries.items():
            connection.execute('INSERT INTO two_view_geometries VALUES (?, ?, 2, ?, ?, ?, ?)', (
                first * MAX_IMAGE_ID + second, len(matches), matches.astype(np.uint32).tobytes(), config,
                None if fundamental is None else fundamental.tobytes(), None if essential is None else essential.tobytes()))
        connection.commit()


def kept_pairs(path):
    with closing(sqlite3.connect(path)) as connection:
        return sorted(split_pair(pair_id) for (pair_id,) in connection.execute('SELECT pair_id FROM two_view_geometries'))


def oriented_keypoints(degrees):
    radians = np.radians(degrees)
    points = np.zeros((len(degrees), 6), dtype=np.float32)
    points[:, 2], points[:, 3] = np.cos(radians), -np.sin(radians)
    points[:, 4], points[:, 5] = np.sin(radians), np.cos(radians)
    return points


def test_rotated(directory, rng):
    # 1-2 方向一致，1-3 整体转了半圈，2-3 七成内点转了半圈
    base = rng.uniform(-180, 180, 100)
    keypoints = {1: oriented_keypoints(base), 2: oriented_keypoints(base + rng.normal(0, 3, 100)),
                 3: oriented_keypoints(base + 180 + rng.normal(0, 3, 100))}
    index = np.arange(100)
    mixed = np.concatenate([np.stack([index[:70], index[:70]], 1), np.stack([index[70:], (index[70:] + 1) % 100], 1)])
    same = np.stack([index, index], 1)
    source = os.path.join(directory, 'rotated.db')
    create_test_database(source, {1: '0001_1.jpg', 2: '0001_2.jpg', 3: '0002_1.jpg'}, keypoints,
                         {(1, 2): (same, 2, None, None), (1, 3): (same, 2, None, None), (2, 3): (mixed, 2, None, None)})
    with open(source, 'rb') as stream:
        before = stream.read()
    output = os.path.join(directory, 'rotated_out.db')
    result = filter_rotated(source, output, 90.0, os.path.join(directory, 'rotated.json'))
    if kept_pairs(output) != [(1, 2)] or result['removed_same_segment'] != 0:
        raise AssertionError(f'rotated 应只留下 1-2：{kept_pairs(output)}，{result}')
    with open(source, 'rb') as stream:
        if stream.read() != before:
            raise AssertionError('原数据库被改动了')
    try:
        filter_rotated(source, source, 90.0, os.path.join(directory, 'again.json'))
    except RuntimeError:
        pass
    else:
        raise AssertionError('输出是原数据库时应当报错')


def write_test_frames(directory, segments):
    # segments：段号 -> 帧数；每段第一张和最后一张是锚帧
    frames_dir = os.path.join(directory, 'frames')
    os.makedirs(frames_dir)
    names = []
    with open(os.path.join(frames_dir, 'frames.csv'), 'w', encoding='utf-8', newline='') as stream:
        writer = csv.writer(stream)
        writer.writerow(['segment', 'frame', 'kind', 'file'])
        for segment, count in segments.items():
            for index in range(count):
                kind = 'start' if index == 0 else 'end' if index == count - 1 else 'window'
                name = f'{segment}_{index * 30:05d}.jpg'
                writer.writerow([segment, index * 30, kind, name])
                names.append(name)
    return frames_dir, names


def skew(vector):
    return np.array([[0, -vector[2], vector[1]], [vector[2], 0, -vector[0]], [-vector[1], vector[0], 0]])


def yaw_rotation(degrees):
    # 绕相机 y 轴（下方）转，cam_from_world
    radians = np.radians(degrees)
    return np.array([[np.cos(radians), 0, -np.sin(radians)], [0, 1, 0], [np.sin(radians), 0, np.cos(radians)]])


def test_skeleton_and_gate(directory):
    # 两段各 30 张；骨架只留同段 3 张以内和锚帧两两的对；核对按骨架的位置和转角删 loop 对
    frames_dir, names = write_test_frames(directory, {'0001': 30, '0002': 30})
    ids = {name: index + 1 for index, name in enumerate(names)}
    images = {image_id: name for name, image_id in ids.items()}
    yaws = {name: (index % 30) * 12.0 for index, name in enumerate(names)}
    centres = {name: np.array([np.cos(np.radians(yaws[name])), 0.0, np.sin(np.radians(yaws[name]))]) * (1 if name < '0002' else 1.1)
               for name in names}
    poses = {name: (yaw_rotation(yaws[name]), centres[name]) for name in names}

    def geometry(first, second, wrong=False):
        rotation_a, centre_a = poses[first]
        rotation_b, centre_b = poses[second]
        relative = rotation_b @ rotation_a.T
        if wrong:
            relative = yaw_rotation(60) @ relative
        translation = -rotation_b @ centre_b + relative @ rotation_a @ centre_a
        essential = skew(translation) @ relative
        return np.zeros((20, 2)), CONFIG_CALIBRATED, None, essential.astype(np.float64)

    pairs = {
        ('0001_00030.jpg', '0001_00090.jpg'): 'sequential',
        ('0001_00000.jpg', '0002_00870.jpg'): 'anchor',
        ('0001_00060.jpg', '0002_00060.jpg'): 'loop-near',
        ('0001_00030.jpg', '0002_00480.jpg'): 'loop-far',
        ('0001_00090.jpg', '0002_00090.jpg'): 'loop-wrong-rotation',
        ('0001_00120.jpg', '0002_00150.jpg'): 'loop-outside',
        ('0001_00030.jpg', '0001_00870.jpg'): 'loop-near-same-segment',
    }
    geometries = {}
    for (first, second), label in pairs.items():
        key = tuple(sorted((ids[first], ids[second])))
        a, b = (first, second) if ids[first] < ids[second] else (second, first)
        geometries[key] = geometry(a, b, wrong=label == 'loop-wrong-rotation')
    source = os.path.join(directory, 'pairs.db')
    create_test_database(source, images, {}, geometries)

    skeleton_db = os.path.join(directory, 'skeleton.db')
    filter_skeleton(source, frames_dir, skeleton_db, 3, os.path.join(directory, 'skeleton.json'))
    expected = sorted(tuple(sorted((ids[a], ids[b]))) for (a, b), label in pairs.items() if label in ('sequential', 'anchor'))
    if kept_pairs(skeleton_db) != expected:
        raise AssertionError(f'skeleton 留下的对不对：{kept_pairs(skeleton_db)}，应为 {expected}')

    reference = os.path.join(directory, 'reference')
    os.makedirs(reference)
    with open(os.path.join(reference, 'cameras.txt'), 'w', encoding='utf-8') as stream:
        stream.write('1 PINHOLE 3840 2160 2380 2380 1920 1080\n')
    with open(os.path.join(reference, 'images.txt'), 'w', encoding='utf-8') as stream:
        for name in names:
            if name == '0002_00150.jpg':
                continue
            rotation, centre = poses[name]
            translation = -rotation @ centre
            quaternion = rotation_to_quaternion(rotation)
            stream.write(f'{ids[name]} {" ".join(map(str, quaternion))} {" ".join(map(str, translation))} 1 {name}\n\n')
    gate_db = os.path.join(directory, 'gate.db')
    result = filter_gate(source, frames_dir, reference, 2.0, gate_db, 3, 1.5, 20.0, os.path.join(directory, 'gate.json'))
    expected = sorted(tuple(sorted((ids[a], ids[b]))) for (a, b), label in pairs.items()
                      if label in ('sequential', 'anchor', 'loop-near', 'loop-near-same-segment'))
    if kept_pairs(gate_db) != expected:
        raise AssertionError(f'gate 留下的对不对：{kept_pairs(gate_db)}，应为 {expected}；{result["counts"]}')
    if result['counts'] != {'kept_sequential': 1, 'kept_anchor': 1, 'kept_loop': 2, 'removed_distance': 1,
                            'removed_rotation': 1, 'removed_outside': 1}:
        raise AssertionError(f'gate 的计数不对：{result["counts"]}')


def rotation_to_quaternion(rotation):
    # 只给自测用：旋转矩阵转 (w, x, y, z)
    w = np.sqrt(max(0.0, 1 + np.trace(rotation))) / 2
    x = np.copysign(np.sqrt(max(0.0, 1 + rotation[0, 0] - rotation[1, 1] - rotation[2, 2])) / 2, rotation[2, 1] - rotation[1, 2])
    y = np.copysign(np.sqrt(max(0.0, 1 - rotation[0, 0] + rotation[1, 1] - rotation[2, 2])) / 2, rotation[0, 2] - rotation[2, 0])
    z = np.copysign(np.sqrt(max(0.0, 1 - rotation[0, 0] - rotation[1, 1] + rotation[2, 2])) / 2, rotation[1, 0] - rotation[0, 1])
    return np.array([w, x, y, z])


def self_test():
    rng = np.random.default_rng(7)
    with tempfile.TemporaryDirectory() as directory:
        test_rotated(directory, rng)
        test_skeleton_and_gate(directory)
    print('FILTER_PAIRS_SELF_TEST_OK')


def main():
    parser = argparse.ArgumentParser(description='筛掉配错的对')
    sub = parser.add_subparsers(dest='command', required=True)
    for name in ('rotated', 'skeleton', 'gate'):
        command = sub.add_parser(name)
        command.add_argument('--config', required=True)
        command.add_argument('--database', required=True)
        command.add_argument('--output', required=True)
        command.add_argument('--report', required=True)
        if name != 'rotated':
            command.add_argument('--frames-dir', required=True)
        if name == 'gate':
            command.add_argument('--reference', required=True)
            command.add_argument('--scale', type=float, required=True)
    sub.add_parser('self-test')
    args = parser.parse_args()
    if args.command == 'self-test':
        self_test()
        return 0
    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['colmap']
    if args.command == 'rotated':
        filter_rotated(args.database, args.output, float(options['max_pair_rotation_deg']), args.report)
    elif args.command == 'skeleton':
        filter_skeleton(args.database, args.frames_dir, args.output, int(options['sequential_overlap']), args.report)
    else:
        filter_gate(args.database, args.frames_dir, args.reference, args.scale, args.output, int(options['sequential_overlap']),
                    float(options['gate_max_distance_m']), float(options['gate_max_rotation_deg']), args.report)
    print('FILTER_PAIRS_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
