"""把 COLMAP 模型摆进 B311 教室的世界坐标：算相似变换，写 COLMAP 的变换文件、alignment.json 和俯视图

世界坐标（大规划第 8 节）：单位米，地面高度 0，原点是地上的记号，前方是站在记号上对着的标志物。
训练数据里的轴是 x 右、y 下、z 前（导入 Unity 时插件把 y 取反，得到 +Y 朝上、+Z 朝前、+X 朝右）。

用法：
    python align_world.py align --config b311.json --frames-dir <帧目录> --model <文本模型目录> --out-dir <输出目录>
        写 sim3.txt（model_transformer 的变换文件）、alignment.json、top_view.png；结束打印 ALIGN_WORLD_DONE
    python align_world.py self-test
        用造出来的教室和相机验证：干净数据、带噪声和离群点的数据都要算回已知变换，镜像的数据必须报错；
        通过时打印 ALIGN_SELF_TEST_OK
"""

import argparse
import csv
import json
import os
import sys

import numpy as np

import colmap_model

# 拟圆时，离圆周不超过半径的这个比例算作圆上的点；走进走出圈的点、锚帧落在圈里，被排除
CIRCLE_INLIER_FRACTION = 0.08
# 找地面时，平滑后的高度直方图从下往上第一次超过最高值的这个比例的那一层是地面
FLOOR_DENSITY_FRACTION = 0.2


class MirrorError(RuntimeError):
    pass


def unit(vector):
    return vector / np.linalg.norm(vector)


def camera_axes(images):
    # 每个相机在世界里的位置和三条轴：右（相机 x）、下（相机 y）、前（相机 z）
    cameras = {}
    for image in images.values():
        rotation = colmap_model.qvec_to_rotmat(image.qvec)
        cameras[image.name] = {'center': -rotation.T @ image.tvec, 'right': rotation[0], 'down': rotation[1],
                               'forward': rotation[2]}
    return cameras


def estimate_up(rights, downs):
    # 云台不让画面歪，相机的"右"都是水平的；和它们都最垂直的方向就是竖直方向
    _, vectors = np.linalg.eigh(rights.T @ rights)
    up = vectors[:, 0]
    if up @ -downs.mean(axis=0) < 0:
        up = -up
    return unit(up)


def horizontal(vectors, up):
    return vectors - np.outer(vectors @ up, up) if vectors.ndim == 2 else vectors - (vectors @ up) * up


def mean_direction(vectors):
    return unit(np.mean([unit(v) for v in vectors], axis=0))


def find_floor(point_heights, camera_heights):
    # 低于全部相机的点里，从下往上第一个够密的层是地面；在它附近取高度的中位数
    below = point_heights[point_heights < camera_heights.min()]
    if below.size < 100:
        raise RuntimeError(f'低于相机的三维点只有 {below.size} 个，找不到地面')
    low = np.percentile(below, 0.5)
    width = (np.median(camera_heights) - low) / 150
    bins = np.arange(low, camera_heights.min() + width, width)
    counts, edges = np.histogram(below, bins=bins)
    smooth = np.convolve(counts, np.array([1, 2, 3, 2, 1]) / 9, mode='same')
    first = int(np.argmax(smooth >= FLOOR_DENSITY_FRACTION * smooth.max()))
    peak = first
    while peak + 1 < len(smooth) and smooth[peak + 1] >= smooth[peak]:
        peak += 1
    centre = (edges[peak] + edges[peak + 1]) / 2
    band = np.abs(point_heights - centre) <= 2 * width
    return float(np.median(point_heights[band])), band


def plane_normal(points):
    centred = points - points.mean(axis=0)
    _, _, vt = np.linalg.svd(centred, full_matrices=False)
    return vt[-1]


def circle_through(a, b, c):
    # 三点定圆；共线时返回 None
    matrix = np.array([[b[0] - a[0], b[1] - a[1]], [c[0] - a[0], c[1] - a[1]]]) * 2
    if abs(np.linalg.det(matrix)) < 1e-12:
        return None
    rhs = np.array([b @ b - a @ a, c @ c - a @ a])
    centre = np.linalg.solve(matrix, rhs)
    return centre, float(np.linalg.norm(a - centre))


def fit_circle(points, rng, iterations=2000):
    # 随机抽三点定圆，取圆周附近点最多的那个，再在这些点上做最小二乘
    # 容差按圆的半径取比例，所以要排除比点群大得多的圆：近乎共线的三点定出的大圆会把所有点都算进去
    spread = float(np.max(np.linalg.norm(points - np.median(points, axis=0), axis=1)))
    best = None
    for _ in range(iterations):
        sample = points[rng.choice(len(points), 3, replace=False)]
        circle = circle_through(*sample)
        if circle is None:
            continue
        centre, radius = circle
        if radius > 1.5 * spread:
            continue
        inliers = np.abs(np.linalg.norm(points - centre, axis=1) - radius) <= CIRCLE_INLIER_FRACTION * radius
        if best is None or inliers.sum() > best.sum():
            best = inliers
    if best is None or best.sum() < 6:
        raise RuntimeError('拟不出圆：圆周附近的点太少')
    chosen = points[best]
    # 代数拟合：x² + y² = 2ax + 2by + c
    design = np.column_stack([2 * chosen[:, 0], 2 * chosen[:, 1], np.ones(len(chosen))])
    a, b, c = np.linalg.lstsq(design, (chosen ** 2).sum(axis=1), rcond=None)[0]
    centre = np.array([a, b])
    radius = float(np.sqrt(c + a * a + b * b))
    residual = np.linalg.norm(chosen - centre, axis=1) - radius
    return {'centre': centre, 'radius': radius, 'inlier_ratio': float(best.mean()),
            'rms_fraction': float(np.sqrt(np.mean(residual ** 2)) / radius)}


def rotation_to_quaternion(rotation):
    # 旋转矩阵转四元数（w, x, y, z），w 取非负
    w = np.sqrt(max(0.0, 1 + np.trace(rotation))) / 2
    x = np.copysign(np.sqrt(max(0.0, 1 + rotation[0, 0] - rotation[1, 1] - rotation[2, 2])) / 2, rotation[2, 1] - rotation[1, 2])
    y = np.copysign(np.sqrt(max(0.0, 1 - rotation[0, 0] + rotation[1, 1] - rotation[2, 2])) / 2, rotation[0, 2] - rotation[2, 0])
    z = np.copysign(np.sqrt(max(0.0, 1 - rotation[0, 0] - rotation[1, 1] + rotation[2, 2])) / 2, rotation[1, 0] - rotation[0, 1])
    quaternion = unit(np.array([w, x, y, z]))
    return quaternion if quaternion[0] >= 0 else -quaternion


def angle_deg(a, b):
    return float(np.degrees(np.arccos(np.clip(unit(a) @ unit(b), -1, 1))))


def compute_alignment(cameras, points, rows, config, rng):
    """cameras：帧名 → 位置和三条轴（COLMAP 坐标）；points：三维点 N×3；rows：frames.csv 的行。
    返回 (比例, 旋转, 平移, 记录)，新坐标 = 比例 × 旋转 × 旧坐标 + 平移"""
    kind_of = {row['file']: row['kind'] for row in rows}
    segment_of = {row['file']: row['segment'] for row in rows}
    names = [name for name in cameras if name in kind_of]
    anchors = [name for name in names if kind_of[name] != 'window']
    if len(anchors) < 6:
        raise RuntimeError(f'注册上的锚帧只有 {len(anchors)} 张')
    rights = np.array([cameras[name]['right'] for name in names])
    downs = np.array([cameras[name]['down'] for name in names])
    centres = np.array([cameras[name]['center'] for name in names])

    up = estimate_up(rights, downs)
    tilts = np.degrees(np.arcsin(np.clip(np.abs(rights @ up), 0, 1)))
    camera_heights = centres @ up
    floor, band = find_floor(points @ up, camera_heights)
    floor_normal = plane_normal(points[band])
    floor_angle = min(angle_deg(floor_normal, up), angle_deg(-floor_normal, up))

    anchor_forwards = horizontal(np.array([cameras[name]['forward'] for name in anchors]), up)
    forward = mean_direction(anchor_forwards)
    forward_spread = [angle_deg(v, forward) for v in anchor_forwards]

    # 镜像检查：相机自己的"右"、竖直向下、前方三条轴按测量值组成的方向，行列式必须为正
    measured_right = mean_direction(horizontal(np.array([cameras[name]['right'] for name in anchors]), up))
    handedness = float(np.linalg.det(np.array([measured_right, -up, forward])))
    if handedness < 0.5:
        raise MirrorError(f'相机的右方、下方、前方组成左手系（行列式 {handedness:.3f}），模型是镜像的')
    rotation = np.array([np.cross(-up, forward), -up, forward])
    if np.linalg.det(rotation) <= 0:
        raise MirrorError('对齐旋转的行列式不为正')

    # 比例：VR 站位每段的相机位置投到水平面拟圆
    station = config['vr_station']
    right_axis = rotation[0]
    circles = {}
    for segment in station['segments']:
        members = [name for name in names if segment_of[name] == segment]
        if len(members) < 10:
            raise RuntimeError(f'VR 站位的段 {segment} 只注册了 {len(members)} 张')
        flat = np.array([[cameras[name]['center'] @ right_axis, cameras[name]['center'] @ forward] for name in members])
        circles[segment] = fit_circle(flat, rng)
    radii = np.array([circle['radius'] for circle in circles.values()])
    scale = station['camera_radius_m'] / float(np.median(radii))

    # 原点：锚帧相机位置的中位数落到地面，再沿前方往回退持机偏移
    anchor_centres = np.array([cameras[name]['center'] for name in anchors])
    # 中位数在对齐后的三条轴上逐轴取，和套过变换后在世界坐标里取的一致
    median_centre = rotation.T @ np.median(anchor_centres @ rotation.T, axis=0)
    on_floor = median_centre - (median_centre @ up - floor) * up
    origin = on_floor - forward * (config['align']['hold_offset_m'] / scale)
    translation = -scale * rotation @ origin

    def to_world(xyz):
        return scale * (xyz - origin) @ rotation.T

    # 记录：都换成米
    anchor_world = to_world(anchor_centres)
    anchor_heights = -anchor_world[:, 1]
    flat_anchor = anchor_world[:, [0, 2]]
    drift = {}
    for segment in sorted({segment_of[name] for name in anchors}):
        ends = {kind_of[name]: to_world(cameras[name]['center']) for name in anchors if segment_of[name] == segment}
        if 'start' in ends and 'end' in ends:
            drift[segment] = round(float(np.linalg.norm(ends['start'] - ends['end'])), 3)
    heights_above_floor = -to_world(points)[:, 1]
    desk = heights_above_floor[(heights_above_floor > 0.5) & (heights_above_floor < 1.0)]
    desk_peak = None
    if desk.size > 50:
        counts, edges = np.histogram(desk, bins=np.arange(0.5, 1.0001, 0.02))
        top = int(np.argmax(counts))
        desk_peak = round(float((edges[top] + edges[top + 1]) / 2), 3)
    scales = {segment: round(station['camera_radius_m'] / circle['radius'], 6) for segment, circle in circles.items()}
    record = {
        'scale': scale,
        'rotation': rotation.tolist(),
        'translation': translation.tolist(),
        'handedness_determinant': round(handedness, 4),
        'up_floor_angle_deg': round(floor_angle, 3),
        'right_tilt_deg': {'p50': round(float(np.percentile(tilts, 50)), 3), 'p90': round(float(np.percentile(tilts, 90)), 3),
                           'max': round(float(tilts.max()), 3)},
        'anchors_registered': len(anchors),
        'anchor_height_m': {'median': round(float(np.median(anchor_heights)), 3), 'min': round(float(anchor_heights.min()), 3),
                            'max': round(float(anchor_heights.max()), 3)},
        'anchor_spread_m': {'median': round(float(np.median(np.linalg.norm(flat_anchor - np.median(flat_anchor, axis=0), axis=1))), 3),
                            'max': round(float(np.max(np.linalg.norm(flat_anchor - np.median(flat_anchor, axis=0), axis=1))), 3)},
        'anchor_forward_spread_deg': {'median': round(float(np.median(forward_spread)), 2), 'max': round(float(np.max(forward_spread)), 2)},
        'segment_start_end_distance_m': drift,
        'scale_source': {'camera_radius_m': station['camera_radius_m'], 'per_segment': scales,
                         'spread': round(float(radii.max() / radii.min() - 1), 4),
                         'circles': {segment: {'radius_m': round(circle['radius'] * scale, 3), 'inlier_ratio': round(circle['inlier_ratio'], 3),
                                               'rms_fraction': round(circle['rms_fraction'], 4)} for segment, circle in circles.items()}},
        'side_evidence': {'anchor_height_median_m': round(float(np.median(anchor_heights)), 3), 'desk_layer_m': desk_peak},
        'origin': {'method': '锚帧相机位置的中位数落到地面，沿前方往回退持机偏移', 'hold_offset_m': config['align']['hold_offset_m'],
                   'error_bound_m': config['align']['origin_error_bound_m']},
    }
    return scale, rotation, translation, record


def write_top_view(path, world_points, world_cameras, segments, anchors):
    import cv2

    size, margin = 1400, 60
    xz = world_points[:, [0, 2]]
    camera_xz = world_cameras[:, [0, 2]]
    low = np.minimum(np.percentile(xz, 1, axis=0), camera_xz.min(axis=0)) - 0.5
    high = np.maximum(np.percentile(xz, 99, axis=0), camera_xz.max(axis=0)) + 0.5
    span = float((high - low).max())
    pixels = (size - 2 * margin) / span

    def to_pixel(xz_values):
        # +X 朝右、+Z 朝上：俯视时面向 +Z，右手边就是图的右边
        u = margin + (xz_values[..., 0] - low[0]) * pixels
        v = size - margin - (xz_values[..., 1] - low[1]) * pixels
        return np.stack([u, v], axis=-1).astype(int)

    image = np.full((size, size, 3), 255, np.uint8)
    for value in np.arange(np.floor(low[0]), high[0] + 1):
        x = to_pixel(np.array([value, low[1]]))[0]
        cv2.line(image, (x, 0), (x, size), (230, 230, 230), 1)
    for value in np.arange(np.floor(low[1]), high[1] + 1):
        y = to_pixel(np.array([low[0], value]))[1]
        cv2.line(image, (0, y), (size, y), (230, 230, 230), 1)
    rng = np.random.default_rng(0)
    pick = rng.choice(len(xz), min(len(xz), 300000), replace=False)
    for u, v in to_pixel(xz[pick]):
        if 0 <= u < size and 0 <= v < size:
            image[v, u] = (150, 150, 150)
    names = sorted(set(segments))
    for index, (point, segment, anchor) in enumerate(zip(to_pixel(camera_xz), segments, anchors)):
        hue = int(180 * names.index(segment) / max(1, len(names)))
        colour = cv2.cvtColor(np.uint8([[[hue, 220, 200]]]), cv2.COLOR_HSV2BGR)[0, 0].tolist()
        cv2.circle(image, tuple(int(c) for c in point), 5 if anchor else 3, (0, 0, 0) if anchor else colour, -1)
    origin = to_pixel(np.array([0.0, 0.0]))
    cv2.circle(image, tuple(int(c) for c in origin), 9, (0, 0, 255), 2)
    for axis, label, colour in (((1.0, 0.0), '+X', (0, 0, 255)), ((0.0, 1.0), '+Z', (255, 0, 0))):
        tip = to_pixel(np.array(axis))
        cv2.arrowedLine(image, tuple(int(c) for c in origin), tuple(int(c) for c in tip), colour, 3, tipLength=0.2)
        cv2.putText(image, label, (int(tip[0]) + 6, int(tip[1]) - 6), cv2.FONT_HERSHEY_SIMPLEX, 0.8, colour, 2)
    cv2.putText(image, 'grid 1 m; black = anchors; red circle = origin (floor marker)', (20, 30),
                cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 0, 0), 2)
    cv2.imwrite(path, image)


def run_align(args):
    with open(args.config, encoding='utf-8') as stream:
        config = json.load(stream)
    with open(os.path.join(args.frames_dir, 'frames.csv'), encoding='utf-8') as stream:
        rows = list(csv.DictReader(stream))
    _, images, points3d = colmap_model.read_model(args.model)
    cameras = camera_axes(images)
    points = np.array([point.xyz for point in points3d.values()])
    rng = np.random.default_rng(0)
    scale, rotation, translation, record = compute_alignment(cameras, points, rows, config, rng)
    quaternion = rotation_to_quaternion(rotation)
    os.makedirs(args.out_dir, exist_ok=True)
    values = [scale, *quaternion, *translation]
    with open(os.path.join(args.out_dir, 'sim3.txt'), 'w', encoding='utf-8', newline='\n') as stream:
        stream.write(' '.join(repr(float(v)) for v in values) + '\n')
    with open(os.path.join(args.out_dir, 'alignment.json'), 'w', encoding='utf-8') as stream:
        json.dump(record, stream, ensure_ascii=False, indent=1)

    kind_of = {row['file']: row['kind'] for row in rows}
    segment_of = {row['file']: row['segment'] for row in rows}
    names = [name for name in cameras if name in kind_of]
    world_cameras = np.array([scale * rotation @ cameras[name]['center'] + translation for name in names])
    world_points = points * scale @ rotation.T + translation
    write_top_view(os.path.join(args.out_dir, 'top_view.png'), world_points, world_cameras,
                   [segment_of[name] for name in names], [kind_of[name] != 'window' for name in names])
    print(json.dumps({key: record[key] for key in ('scale', 'up_floor_angle_deg', 'right_tilt_deg', 'anchor_height_m',
                                                    'anchor_spread_m', 'anchor_forward_spread_deg', 'scale_source',
                                                    'side_evidence')}, ensure_ascii=False, indent=1))
    print('ALIGN_WORLD_DONE')
    return 0


# ---- 自测 ----

def synthetic_scene(rng, noise):
    """在目标坐标（x 右、y 下、z 前，米，原点是记号）里造一个教室和几段相机。返回点、相机和 frames.csv 的行"""
    def layer(count, x_range, z_range, y):
        return np.column_stack([rng.uniform(*x_range, count), np.full(count, y), rng.uniform(*z_range, count)])

    points = [layer(6000, (-4, 4), (-3, 6), 0.0),                        # 地面
              layer(4000, (-3, 3), (1, 5), -0.75),                       # 桌面一层
              layer(3000, (-4, 4), (-3, 6), -3.0)]                      # 天花板
    for x in (-4.0, 4.0):
        points.append(np.column_stack([np.full(3000, x), rng.uniform(-3, 0, 3000), rng.uniform(-3, 6, 3000)]))
    points.append(np.column_stack([rng.uniform(-4, 4, 3000), rng.uniform(-3, 0, 3000), np.full(3000, 6.0)]))
    points = np.vstack(points)
    if noise:
        points += rng.normal(0, 0.01, points.shape)
        outliers = np.column_stack([rng.uniform(-4, 4, 300), rng.uniform(0.2, 1.0, 300), rng.uniform(-3, 6, 300)])
        points = np.vstack([points, outliers])

    cameras, rows = {}, []

    def add(segment, kind, index, centre, yaw, pitch):
        if noise:
            centre = centre + rng.normal(0, 0.02, 3)
            yaw += np.radians(rng.normal(0, 2))
        forward = np.array([np.sin(yaw) * np.cos(pitch), -np.sin(pitch), np.cos(yaw) * np.cos(pitch)])
        right = np.array([np.cos(yaw), 0.0, -np.sin(yaw)])
        down = np.cross(forward, right)
        name = f'{segment}_{index:05d}.jpg'
        cameras[name] = {'center': centre, 'right': right, 'down': down, 'forward': forward}
        rows.append({'file': name, 'segment': segment, 'kind': kind})

    eye = 1.3
    segments = [f'{n:04d}' for n in range(1, 25)]
    station = {'0010': 0.0, '0011': np.radians(-20), '0012': np.radians(20)}
    for number, segment in enumerate(segments):
        segment = f'{number + 1:04d}'
        add(segment, 'start', 0, np.array([0.0, -eye, 0.3]), 0.0, 0.0)
        if segment in station:
            radius = 0.7 + (rng.normal(0, 0.02) if noise else 0)
            for step in range(60):
                angle = 2 * np.pi * step / 60
                add(segment, 'window', step + 1, np.array([radius * np.sin(angle), -eye, radius * np.cos(angle)]), angle,
                    station[segment])
        else:
            start = rng.uniform([-3, 0.5], [3, 5])
            for step in range(30):
                position = start + step * 0.1 * np.array([np.cos(number), np.sin(number)])
                add(segment, 'window', step + 1, np.array([position[0], -eye - 0.2 * np.sin(step), position[1]]),
                    rng.uniform(0, 2 * np.pi), np.radians(rng.uniform(-10, 10)))
        add(segment, 'end', 99, np.array([0.0, -eye, 0.3]), 0.0, 0.0)
    return points, cameras, rows


def scramble(points, cameras, rotation, scale, translation, mirror):
    # 按已知的相似变换（可带镜像）把目标坐标里的场景搬到"COLMAP 坐标"
    reflect = np.diag([-1.0, 1.0, 1.0]) if mirror else np.eye(3)
    linear = scale * rotation @ reflect
    moved = {}
    for name, camera in cameras.items():
        moved[name] = {'center': linear @ camera['center'] + translation,
                       'right': rotation @ reflect @ camera['right'], 'down': rotation @ reflect @ camera['down'],
                       'forward': rotation @ reflect @ camera['forward']}
    return points @ linear.T + translation, moved


def random_rotation(rng):
    q = unit(rng.normal(size=4))
    w, x, y, z = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
                     [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
                     [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)]])


def self_test():
    config = {'vr_station': {'segments': ['0010', '0011', '0012'], 'camera_radius_m': 0.7},
              'align': {'hold_offset_m': 0.3, 'origin_error_bound_m': 0.15}}
    rng = np.random.default_rng(42)
    true_rotation = random_rotation(rng)
    true_scale = 3.7
    true_translation = np.array([12.0, -4.0, 7.5])
    failures = []
    for label, noise, limits in (('干净', False, (0.1, 0.001, 0.01)), ('噪声和离群点', True, (1.0, 0.02, 0.05))):
        points, cameras, rows = synthetic_scene(np.random.default_rng(7), noise)
        moved_points, moved_cameras = scramble(points, cameras, true_rotation, true_scale, true_translation, False)
        scale, rotation, translation, record = compute_alignment(moved_cameras, moved_points, rows, config, np.random.default_rng(0))
        rotation_error = angle_deg_of_rotation(rotation @ true_rotation)
        scale_error = abs(scale * true_scale - 1)
        origin_world = scale * rotation @ (true_translation) + translation
        origin_error = float(np.linalg.norm(origin_world))
        print(f'{label}：旋转误差 {rotation_error:.4f} 度，比例误差 {scale_error:.4%}，原点误差 {origin_error * 100:.2f} 厘米，'
              f'地面夹角 {record["up_floor_angle_deg"]} 度，三圈比例相差 {record["scale_source"]["spread"]:.2%}')
        if rotation_error > limits[0] or scale_error > limits[1] or origin_error > limits[2]:
            failures.append(label)
    points, cameras, rows = synthetic_scene(np.random.default_rng(7), False)
    moved_points, moved_cameras = scramble(points, cameras, true_rotation, true_scale, true_translation, True)
    try:
        compute_alignment(moved_cameras, moved_points, rows, config, np.random.default_rng(0))
        print('镜像：没有报错')
        failures.append('镜像')
    except MirrorError as error:
        print(f'镜像：按预期报错（{error}）')
    if failures:
        raise RuntimeError('自测失败：' + '、'.join(failures))
    print('ALIGN_SELF_TEST_OK')
    return 0


def angle_deg_of_rotation(rotation):
    return float(np.degrees(np.arccos(np.clip((np.trace(rotation) - 1) / 2, -1, 1))))


def main():
    parser = argparse.ArgumentParser(description='把 COLMAP 模型摆进 B311 的世界坐标')
    sub = parser.add_subparsers(dest='command', required=True)
    align = sub.add_parser('align')
    align.add_argument('--config', required=True)
    align.add_argument('--frames-dir', required=True)
    align.add_argument('--model', required=True)
    align.add_argument('--out-dir', required=True)
    sub.add_parser('self-test')
    args = parser.parse_args()
    if args.command == 'align':
        return run_align(args)
    return self_test()


if __name__ == '__main__':
    sys.exit(main())
