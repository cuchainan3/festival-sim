"""去掉画面转了半圈才配上的对，再交给建模

B311 用机械云台拍，画面不歪也不倒，两张帧里的同一处特征方向应当差不多；
内点特征方向差的中位数接近 180 度的对，多半是对称、重复的图案（成排的桌椅、地砖、窗格）配错了地方。
2026-12-10 查过：留着这些对，建出的模型里约三分之一的帧是倒着放的。

用法：
    python filter_pairs.py filter --config b311.json --database <database.db> --output <新数据库> --report <json>
        把数据库复制一份，在副本里删掉内点特征方向差的中位数超过 colmap.max_pair_rotation_deg 的对
        （two_view_geometries 的行），原数据库只读；方向差的分布和删掉的对写进 report；结束打印 FILTER_PAIRS_DONE
    python filter_pairs.py self-test
        造一个小数据库验证：方向一致的对留下，转了半圈的、大半内点转了半圈的对删掉，原数据库不变；
        通过时打印 FILTER_PAIRS_SELF_TEST_OK
"""

import argparse
import json
import os
import shutil
import sqlite3
import sys
import tempfile
from collections import Counter
from contextlib import closing

import numpy as np

# COLMAP 把一对图像的编号合成 pair_id = 小编号 × 这个数 + 大编号
MAX_IMAGE_ID = 2147483647
HISTOGRAM_BIN_DEG = 15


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
    names = {image_id: name for image_id, name in connection.execute('SELECT image_id, name FROM images')}
    pairs = []
    for pair_id, rows, data in connection.execute('SELECT pair_id, rows, data FROM two_view_geometries WHERE rows > 0'):
        first, second = divmod(pair_id, MAX_IMAGE_ID)
        matches = np.frombuffer(data, dtype=np.uint32).reshape(rows, 2)
        difference = orientations[first][matches[:, 0]] - orientations[second][matches[:, 1]]
        difference = np.abs((difference + 180) % 360 - 180)
        pairs.append({'pair_id': pair_id, 'names': (names[first], names[second]), 'inliers': int(rows),
                      'rotation': float(np.median(difference))})
    return pairs


def group_of(name):
    # 帧名是"段号_帧号.jpg"，按段号统计
    return name.split('_', 1)[0]


def filter_database(database, output, max_rotation, report):
    if os.path.abspath(database) == os.path.abspath(output):
        raise RuntimeError('输出不能是原数据库')
    if os.path.exists(output):
        raise RuntimeError(f'输出已存在：{output}')
    with closing(sqlite3.connect(f'file:{database}?mode=ro', uri=True)) as source:
        pairs = pair_rotations(source)
    if not pairs:
        raise RuntimeError('数据库里没有配上的对')
    removed = [pair for pair in pairs if pair['rotation'] > max_rotation]

    shutil.copyfile(database, output)
    with closing(sqlite3.connect(output)) as target:
        target.executemany('DELETE FROM two_view_geometries WHERE pair_id = ?', [(pair['pair_id'],) for pair in removed])
        target.commit()
        left = target.execute('SELECT COUNT(*) FROM two_view_geometries WHERE rows > 0').fetchone()[0]
    if left != len(pairs) - len(removed):
        raise RuntimeError(f'副本里剩 {left} 对，应剩 {len(pairs) - len(removed)} 对')

    histogram = Counter(int(pair['rotation'] // HISTOGRAM_BIN_DEG) * HISTOGRAM_BIN_DEG for pair in pairs)
    by_group = Counter(tuple(sorted(group_of(name) for name in pair['names'])) for pair in removed)
    summary = (f'配上的对 {len(pairs)} 个，方向差中位数超过 {max_rotation:g} 度的删掉 {len(removed)} 个'
               f'（{len(removed) / len(pairs):.1%}），剩 {left} 个')
    result = {
        'max_rotation_deg': max_rotation, 'pairs': len(pairs), 'removed': len(removed), 'kept': left,
        'histogram_deg': {str(start): count for start, count in sorted(histogram.items())},
        'removed_inliers_median': int(np.median([pair['inliers'] for pair in removed])) if removed else None,
        'removed_same_segment': sum(1 for pair in removed if group_of(pair['names'][0]) == group_of(pair['names'][1])),
        'removed_by_segments': {'-'.join(key): count for key, count in by_group.most_common(30)},
        'summary': summary,
    }
    with open(report, 'w', encoding='utf-8') as stream:
        json.dump(result, stream, ensure_ascii=False, indent=1)
    print(summary)
    print('方向差分布（每 15 度一档）：' + '，'.join(f'{start}～{start + HISTOGRAM_BIN_DEG} 度 {count}'
                                          for start, count in sorted(histogram.items())))
    return result


def build_test_database(path, rng):
    # 三张图各 100 个特征点；1-2 方向一致，1-3 整体转了半圈，2-3 七成内点转了半圈
    with closing(sqlite3.connect(path)) as connection:
        connection.execute('CREATE TABLE images (image_id INTEGER PRIMARY KEY, name TEXT)')
        connection.execute('CREATE TABLE keypoints (image_id INTEGER PRIMARY KEY, rows INTEGER, cols INTEGER, data BLOB)')
        connection.execute('CREATE TABLE two_view_geometries (pair_id INTEGER PRIMARY KEY, rows INTEGER, cols INTEGER, data BLOB)')
        base = rng.uniform(-180, 180, 100)
        turned = {1: base, 2: base + rng.normal(0, 3, 100), 3: base + 180 + rng.normal(0, 3, 100)}
        for image_id, degrees in turned.items():
            radians = np.radians(degrees)
            keypoints = np.zeros((100, 6), dtype=np.float32)
            keypoints[:, 2], keypoints[:, 3] = np.cos(radians), -np.sin(radians)
            keypoints[:, 4], keypoints[:, 5] = np.sin(radians), np.cos(radians)
            connection.execute('INSERT INTO images VALUES (?, ?)', (image_id, f'000{image_id}_00001.jpg'))
            connection.execute('INSERT INTO keypoints VALUES (?, 100, 6, ?)', (image_id, keypoints.tobytes()))
        index = np.arange(100, dtype=np.uint32)
        mixed = np.concatenate([np.stack([index[:70], index[:70]], 1), np.stack([index[70:], (index[70:] + 1) % 100], 1)])
        geometries = {(1, 2): np.stack([index, index], 1), (1, 3): np.stack([index, index], 1), (2, 3): mixed}
        for (first, second), matches in geometries.items():
            connection.execute('INSERT INTO two_view_geometries VALUES (?, ?, 2, ?)',
                               (first * MAX_IMAGE_ID + second, len(matches), matches.astype(np.uint32).tobytes()))
        connection.commit()


def self_test():
    rng = np.random.default_rng(7)
    with tempfile.TemporaryDirectory() as directory:
        source = os.path.join(directory, 'database.db')
        output = os.path.join(directory, 'filtered.db')
        build_test_database(source, rng)
        with open(source, 'rb') as stream:
            before = stream.read()
        result = filter_database(source, output, 90.0, os.path.join(directory, 'report.json'))
        with closing(sqlite3.connect(output)) as connection:
            kept = sorted(divmod(pair_id, MAX_IMAGE_ID) for (pair_id,) in connection.execute('SELECT pair_id FROM two_view_geometries'))
        if kept != [(1, 2)]:
            raise AssertionError(f'应只留下 1-2，实际留下 {kept}')
        if result['removed'] != 2 or result['removed_same_segment'] != 0:
            raise AssertionError(f'统计不对：{result}')
        with open(source, 'rb') as stream:
            if stream.read() != before:
                raise AssertionError('原数据库被改动了')
        try:
            filter_database(source, source, 90.0, os.path.join(directory, 'again.json'))
        except RuntimeError:
            pass
        else:
            raise AssertionError('输出是原数据库时应当报错')
    print('FILTER_PAIRS_SELF_TEST_OK')


def main():
    parser = argparse.ArgumentParser(description='去掉画面转了半圈才配上的对')
    sub = parser.add_subparsers(dest='command', required=True)
    run = sub.add_parser('filter')
    run.add_argument('--config', required=True)
    run.add_argument('--database', required=True)
    run.add_argument('--output', required=True)
    run.add_argument('--report', required=True)
    sub.add_parser('self-test')
    args = parser.parse_args()
    if args.command == 'self-test':
        self_test()
        return 0
    with open(args.config, encoding='utf-8') as stream:
        max_rotation = float(json.load(stream)['colmap']['max_pair_rotation_deg'])
    filter_database(args.database, args.output, max_rotation, args.report)
    print('FILTER_PAIRS_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
