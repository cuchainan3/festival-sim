"""把两个参考视角各自风格化的结果按位置拼成一份 .ply，由 run_b311.ps1 -Step merge 调用

用法：
    python merge_styled.py --ply-a <第一个参考视角的风格化 .ply> --camera-a <view\\ref_camera.json>
            --ply-b <第二个参考视角的风格化 .ply> --camera-b <view2\\ref_camera.json>
            --out-ply <拼好的 .ply> --stats <统计 json> [--seams <偏航 1> <偏航 2>]

两份都从同一个日常版风格化而来，几何对齐、表头一样（ReGS 的结果是 0 阶球谐）。以记号（原点）为中心，
看每个高斯中心的水平方向离哪个参考视角的朝向近，就取那一份里的它；两个朝向时，分界是过记号的一条竖直平面。
给了 --seams 时改按扇区分：两个偏航角（Unity，0 度朝 +Z、向 +X 为正）把一圈分成两段，含第一个参考视角朝向的那段归第一份。
坐标：训练数据是 x 右、y 下、z 前，Unity 里 y 取反，水平面上的 x、z 两边一样，所以直接用 ref_camera.json 的 Unity 朝向。
结束时打印 MERGE_STYLED_DONE。
"""

import argparse
import json
import math

import numpy as np

PLY_TYPES = {'float': 'f4', 'float32': 'f4', 'double': 'f8', 'uchar': 'u1', 'uint8': 'u1', 'int': 'i4', 'uint': 'u4'}


def read_ply(path):
    # 只认 binary_little_endian、只有 vertex 一种元素的 .ply（3DGS 和 ReGS 写的都是这样）
    with open(path, 'rb') as stream:
        header = []
        while True:
            line = stream.readline()
            if not line:
                raise RuntimeError(f'{path} 没有 end_header')
            text = line.decode('ascii').rstrip('\r\n')
            header.append(text)
            if text == 'end_header':
                break
        if 'format binary_little_endian 1.0' not in header:
            raise RuntimeError(f'{path} 不是 binary_little_endian')
        elements = [text for text in header if text.startswith('element ')]
        if len(elements) != 1 or not elements[0].startswith('element vertex '):
            raise RuntimeError(f'{path} 的元素不是只有 vertex：{elements}')
        count = int(elements[0].split()[-1])
        fields = []
        for text in header:
            if text.startswith('property '):
                _, kind, name = text.split()
                fields.append((name, '<' + PLY_TYPES[kind]))
        data = np.fromfile(stream, dtype=np.dtype(fields), count=count)
    if len(data) != count:
        raise RuntimeError(f'{path} 只读到 {len(data)} 个高斯，表头写的是 {count}')
    return header, data


def write_ply(path, header, data):
    lines = [f'element vertex {len(data)}' if text.startswith('element vertex ') else text for text in header]
    with open(path, 'wb') as stream:
        stream.write(('\n'.join(lines) + '\n').encode('ascii'))
        data.tofile(stream)


def heading(camera_path):
    # 参考相机朝向在水平面上的单位向量（x, z）和对应的 Unity 偏航角
    with open(camera_path, encoding='utf-8') as stream:
        info = json.load(stream)
    forward = info['unity']['forward']
    vector = np.array([forward[0], forward[2]], dtype=np.float64)
    norm = np.linalg.norm(vector)
    if norm < 1e-6:
        raise RuntimeError(f'{camera_path} 的相机几乎竖直朝向，定不了水平方向')
    return info['frame'], vector / norm


def sector_containing(seams, yaw):
    # 两个分界把一圈分成两段，返回含 yaw 的那段（起点、终点，按偏航角增大的方向走）
    first, second = seams
    if (yaw - first) % 360.0 <= (second - first) % 360.0:
        return first, second
    return second, first


def main():
    parser = argparse.ArgumentParser(description='两个参考视角的风格化结果按位置拼成一份')
    parser.add_argument('--ply-a', required=True)
    parser.add_argument('--camera-a', required=True)
    parser.add_argument('--ply-b', required=True)
    parser.add_argument('--camera-b', required=True)
    parser.add_argument('--out-ply', required=True)
    parser.add_argument('--stats', required=True)
    parser.add_argument('--seams', type=float, nargs=2, metavar=('YAW1', 'YAW2'),
                        help='按扇区分时的两个分界偏航角（度）；不给时按离哪个朝向近分')
    args = parser.parse_args()

    header_a, data_a = read_ply(args.ply_a)
    header_b, data_b = read_ply(args.ply_b)
    if data_a.dtype != data_b.dtype:
        raise RuntimeError(f'两份的属性不一样：{data_a.dtype.names} 和 {data_b.dtype.names}')
    frame_a, heading_a = heading(args.camera_a)
    frame_b, heading_b = heading(args.camera_b)
    turn = math.degrees(math.acos(float(np.clip(heading_a @ heading_b, -1.0, 1.0))))

    yaw_a = math.degrees(math.atan2(*heading_a))

    # 离哪个朝向近：比两个单位朝向和水平位置的点积，大的那个近；正好在分界上的归第一份
    def side_a(data):
        position = np.stack([data['x'], data['z']], axis=1).astype(np.float64)
        if args.seams is None:
            return position @ heading_a >= position @ heading_b
        start, end = sector_containing(args.seams, yaw_a)
        yaw = np.degrees(np.arctan2(position[:, 0], position[:, 1]))
        return (yaw - start) % 360.0 <= (end - start) % 360.0

    keep_a = side_a(data_a)
    keep_b = ~side_a(data_b)
    if not keep_a.any() or not keep_b.any():
        raise RuntimeError(f'有一份一个高斯也没取到（{int(keep_a.sum())}、{int(keep_b.sum())}），两个参考视角的朝向可能填反或几乎一样')
    merged = np.concatenate([data_a[keep_a], data_b[keep_b]])
    write_ply(args.out_ply, header_a, merged)

    if args.seams is None:
        # 分界平面的法线是两个朝向之差；平面在水平面上的走向（Unity 偏航角，0 度朝 +Z）是它转 90 度
        normal = heading_a - heading_b
        boundary_yaw = math.degrees(math.atan2(-normal[1], normal[0]))
        boundary = sorted(round((boundary_yaw + offset + 180) % 360 - 180, 1) for offset in (0, 180))
    else:
        boundary = sorted(round((value + 180) % 360 - 180, 1) for value in args.seams)
    stats = {
        'a': {'ply': args.ply_a, 'frame': frame_a, 'yaw_deg': round(math.degrees(math.atan2(*heading_a)), 2),
              'gaussians': int(len(data_a)), 'kept': int(keep_a.sum())},
        'b': {'ply': args.ply_b, 'frame': frame_b, 'yaw_deg': round(math.degrees(math.atan2(*heading_b)), 2),
              'gaussians': int(len(data_b)), 'kept': int(keep_b.sum())},
        'merged_gaussians': int(len(merged)),
        'heading_turn_deg': round(turn, 2),
        'boundary_yaw_deg': boundary,
        'rule': 'nearest_heading' if args.seams is None else 'sector',
    }
    with open(args.stats, 'w', encoding='utf-8') as stream:
        json.dump(stats, stream, ensure_ascii=False, indent=2)
    print(f'{frame_a}（朝向 {stats["a"]["yaw_deg"]} 度）取 {stats["a"]["kept"]}/{stats["a"]["gaussians"]} 个，'
          f'{frame_b}（朝向 {stats["b"]["yaw_deg"]} 度）取 {stats["b"]["kept"]}/{stats["b"]["gaussians"]} 个，'
          f'拼好 {stats["merged_gaussians"]} 个；分界在偏航 {boundary[0]}、{boundary[1]} 度', flush=True)
    print('MERGE_STYLED_DONE')


if __name__ == '__main__':
    main()
