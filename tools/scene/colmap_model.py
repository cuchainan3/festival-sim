"""读 COLMAP 的文本模型（model_converter --output_type TXT 的输出：cameras.txt、images.txt、points3D.txt）

对齐、检查、渲染都从这里读，不导入 3DGS 工作副本里的 colmap_loader.py（它只能在工作副本的进程里用）。
只读三份文件，4.x 新加的 rigs.txt、frames.txt 不读。

    read_model(目录) -> (cameras, images, points)，三个都是按 id 索引的字典
    qvec_to_rotmat(qvec)       四元数（w, x, y, z）转旋转矩阵
    camera_center(image)       相机在世界坐标里的位置，-R^T t

命令行：python colmap_model.py summary <文本模型目录>，打印相机、注册的图像、三维点的个数和平均重投影误差
"""

import argparse
import json
import os
import sys
from collections import namedtuple

import numpy as np

Camera = namedtuple('Camera', 'id model width height params')
# qvec 是 cam_from_world 的旋转（w, x, y, z），tvec 是平移；point3d_ids 与二维点一一对应，-1 表示没有三维点
Image = namedtuple('Image', 'id qvec tvec camera_id name xys point3d_ids')
Point3D = namedtuple('Point3D', 'id xyz rgb error image_ids')


def _data_lines(path):
    # 去掉注释行，保留空行：images.txt 里没有二维点的图像，第二行是空的
    with open(path, encoding='utf-8') as stream:
        return [line.rstrip('\n') for line in stream if not line.startswith('#')]


def read_cameras(path):
    cameras = {}
    for line in _data_lines(path):
        if not line.strip():
            continue
        fields = line.split()
        camera = Camera(int(fields[0]), fields[1], int(fields[2]), int(fields[3]), np.array([float(v) for v in fields[4:]]))
        cameras[camera.id] = camera
    return cameras


def read_images(path):
    lines = _data_lines(path)
    # 末尾可能多一个空行；图像是两行一组
    while lines and not lines[-1].strip() and len(lines) % 2 == 1:
        lines.pop()
    if len(lines) % 2 != 0:
        raise ValueError(f'{path} 的数据行数不是偶数：{len(lines)}')
    images = {}
    for header, points in zip(lines[0::2], lines[1::2]):
        fields = header.split()
        values = np.array([float(v) for v in points.split()]).reshape(-1, 3) if points.strip() else np.zeros((0, 3))
        image = Image(
            id=int(fields[0]),
            qvec=np.array([float(v) for v in fields[1:5]]),
            tvec=np.array([float(v) for v in fields[5:8]]),
            camera_id=int(fields[8]),
            name=' '.join(fields[9:]),
            xys=values[:, :2],
            point3d_ids=values[:, 2].astype(np.int64))
        images[image.id] = image
    return images


def read_points3d(path):
    points = {}
    for line in _data_lines(path):
        if not line.strip():
            continue
        fields = line.split()
        track = np.array([int(v) for v in fields[8:]], dtype=np.int64)
        point = Point3D(
            id=int(fields[0]),
            xyz=np.array([float(v) for v in fields[1:4]]),
            rgb=np.array([int(v) for v in fields[4:7]], dtype=np.uint8),
            error=float(fields[7]),
            image_ids=track[0::2])
        points[point.id] = point
    return points


def read_model(directory):
    return (read_cameras(os.path.join(directory, 'cameras.txt')),
            read_images(os.path.join(directory, 'images.txt')),
            read_points3d(os.path.join(directory, 'points3D.txt')))


def qvec_to_rotmat(qvec):
    w, x, y, z = qvec / np.linalg.norm(qvec)
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
        [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
        [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)]])


def camera_center(image):
    return -qvec_to_rotmat(image.qvec).T @ image.tvec


def summarize(directory):
    cameras, images, points = read_model(directory)
    errors = np.array([point.error for point in points.values()]) if points else np.zeros(0)
    return {
        'cameras': {str(c.id): {'model': c.model, 'width': c.width, 'height': c.height, 'params': [round(float(v), 6) for v in c.params]}
                    for c in cameras.values()},
        'registered_images': len(images),
        'points3d': len(points),
        'mean_reprojection_error': round(float(errors.mean()), 4) if errors.size else None,
        'mean_track_length': round(float(np.mean([len(p.image_ids) for p in points.values()])), 2) if points else None,
    }


def main():
    parser = argparse.ArgumentParser(description='读 COLMAP 的文本模型')
    sub = parser.add_subparsers(dest='command', required=True)
    summary = sub.add_parser('summary', help='打印模型的概况')
    summary.add_argument('directory')
    args = parser.parse_args()
    if args.command == 'summary':
        print(json.dumps(summarize(args.directory), ensure_ascii=False, indent=1))
    return 0


if __name__ == '__main__':
    sys.exit(main())
