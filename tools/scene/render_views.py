"""在原版 3DGS 工作副本里加载训练结果，按给定的相机渲染，由 run_b311.ps1 调用

用法（在 3DGS 工作副本目录里运行，3DGS 的包从 --gs-dir 导入）：
    python render_views.py ring --gs-dir <3DGS 工作副本> --model <训练输出> --iteration 30000 --dataset <数据集>
            --config b311.json --out-dir <复核目录>
        记号上方眼高处的环视图：朝向每 yaw_step_deg 度一张，俯仰取 pitches_deg，背景黑；
        写 ring_y<朝向>_p<俯仰>.png 和总览 ring_overview.jpg
    python render_views.py ref --gs-dir <3DGS 工作副本> --model <训练输出> --iteration 30000 --dataset <数据集>
            --frame <帧名> --out-dir <参考视角目录>
        按数据集里这张帧的相机渲染，写 ref_photo.jpg、ref_render.png、ref_camera.json、ref_check.png 四个文件
    python render_views.py depth --gs-dir <3DGS 工作副本> --model <训练输出> --iteration 30000 --dataset <数据集>
            --config b311.json --out-dir <复核目录>
        环视图那些相机下的深度（每个像素上按不透明度叠加的相机坐标 z，背景为 0），
        写 ring_depth.npz（键是环视图的文件名去掉 .png，float16），风格化前后按它核对几何没变
    python render_views.py score --gs-dir <3DGS 工作副本> --model <训练输出> --iteration 30000 --dataset <数据集>
            [--sparse <模型目录>] --min-psnr 18 --out-dir <输出目录>
        按模型里每张帧自己的相机渲染训练尺寸的图，和 images_2 里的原图比 PSNR、边缘相关，
        写 view_scores.csv；PSNR 低于 --min-psnr 的帧名写进 misplaced_views.txt（image_deleter 认的名单）
结束时打印 RENDER_VIEWS_DONE。

坐标：训练数据是 x 右、y 下、z 前（地面 y = 0，记号在原点）；Unity 里把 y 取反。
--model 的 .ply 可以是原版 3DGS 的（3 阶球谐），也可以是 ReGS 风格化的（只有基础颜色，0 阶）：阶数从表头读。
"""

import argparse
import csv
import json
import math
import os
import shutil
import sys

import cv2
import numpy as np

import image_metrics

ZNEAR = 0.01
ZFAR = 100.0


class Renderer:
    """加载一份训练结果，按相机的位置、朝向和视角渲染成 BGR 图"""

    def __init__(self, gs_dir, model, iteration):
        sys.path.insert(0, gs_dir)
        import torch
        from arguments import PipelineParams
        from gaussian_renderer import render
        from scene import GaussianModel
        from scene.cameras import MiniCam
        from utils.graphics_utils import getProjectionMatrix, getWorld2View2

        self._torch = torch
        self._render = render
        self._mini_cam = MiniCam
        self._projection = getProjectionMatrix
        self._world_to_view = getWorld2View2
        parser = argparse.ArgumentParser()
        self._pipe = PipelineParams(parser).extract(parser.parse_args([]))
        self._background = torch.zeros(3, dtype=torch.float32, device='cuda')
        path = os.path.join(model, 'point_cloud', f'iteration_{iteration}', 'point_cloud.ply')
        sh_degree = ply_sh_degree(path)
        self.gaussians = GaussianModel(sh_degree)
        self.gaussians.load_ply(path)
        print(f'载入 {self.gaussians.get_xyz.shape[0]} 个高斯（第 {iteration} 次迭代，球谐 {sh_degree} 阶）', flush=True)

    def _camera(self, camera_to_world, position, width, height, fov_x, fov_y):
        # camera_to_world 的三列是相机的右、下、前在世界里的方向；3DGS 的 R 就是它，T 是世界到相机的平移
        torch = self._torch
        translation = -camera_to_world.T @ position
        view = torch.tensor(self._world_to_view(camera_to_world, translation)).transpose(0, 1).cuda()
        projection = self._projection(znear=ZNEAR, zfar=ZFAR, fovX=fov_x, fovY=fov_y).transpose(0, 1).cuda()
        full = view.unsqueeze(0).bmm(projection.unsqueeze(0)).squeeze(0)
        return self._mini_cam(width, height, fov_y, fov_x, ZNEAR, ZFAR, view, full)

    def render(self, camera_to_world, position, width, height, fov_x, fov_y):
        torch = self._torch
        camera = self._camera(camera_to_world, position, width, height, fov_x, fov_y)
        with torch.no_grad():
            image = self._render(camera, self.gaussians, self._pipe, self._background)['render']
        rgb = (image.clamp(0.0, 1.0).permute(1, 2, 0).cpu().numpy() * 255.0 + 0.5).astype(np.uint8)
        return cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR)

    def render_depth(self, camera_to_world, position, width, height, fov_x, fov_y):
        # 照 ReGS 的 depth_render：每个高斯在相机坐标里的 z 当颜色渲染，得到按不透明度叠加的深度（米），背景为 0
        torch = self._torch
        camera = self._camera(camera_to_world, position, width, height, fov_x, fov_y)
        with torch.no_grad():
            xyz = self.gaussians.get_xyz
            points = torch.cat([xyz, torch.ones_like(xyz[:, :1])], dim=1) @ camera.world_view_transform
            depth = (points[:, 2] / points[:, 3]).unsqueeze(1).repeat(1, 3)
            image = self._render(camera, self.gaussians, self._pipe, self._background, override_color=depth)['render']
        return image[0].cpu().numpy()


def ply_sh_degree(path):
    # 表头里 f_rest_* 的个数是 3 × ((阶数 + 1)² - 1)；ReGS 风格化的结果没有 f_rest，是 0 阶
    rest = 0
    with open(path, 'rb') as stream:
        for line in stream:
            text = line.decode('ascii', errors='replace').strip()
            if text.startswith('property') and text.split()[-1].startswith('f_rest_'):
                rest += 1
            if text == 'end_header':
                break
    degree = round(math.sqrt(rest / 3 + 1)) - 1
    if 3 * ((degree + 1) ** 2 - 1) != rest:
        raise RuntimeError(f'{path} 有 {rest} 个 f_rest，对不上任何球谐阶数')
    return degree


def read_dataset_model(gs_dir, dataset, sparse=None):
    # sparse 不给时读数据集自己的 sparse\0；删帧后的模型在别的目录，图片仍在数据集里
    sys.path.insert(0, gs_dir)
    from scene.colmap_loader import read_extrinsics_binary, read_intrinsics_binary

    sparse = sparse or os.path.join(dataset, 'sparse', '0')
    cameras = read_intrinsics_binary(os.path.join(sparse, 'cameras.bin'))
    images = read_extrinsics_binary(os.path.join(sparse, 'images.bin'))
    return cameras, images


def field_of_view(camera):
    # 去畸变后是针孔相机，参数 fx、fy、cx、cy；3DGS 只用焦距算视角，假定主点在中心
    if camera.model != 'PINHOLE':
        raise RuntimeError(f'数据集的相机是 {camera.model}，不是去畸变后的 PINHOLE')
    fx, fy = camera.params[0], camera.params[1]
    return 2.0 * math.atan(camera.width / (2.0 * fx)), 2.0 * math.atan(camera.height / (2.0 * fy))


def train_size(dataset, name):
    image = cv2.imread(os.path.join(dataset, 'images_2', name))
    if image is None:
        raise RuntimeError(f'读不出 images_2\\{name}')
    return image.shape[1], image.shape[0]


def ring_rotation(yaw_deg, pitch_deg):
    # 朝向从 +Z 往 +X 转为正，抬头为正；y 朝下，所以抬头时前方的 y 是负的
    yaw, pitch = math.radians(yaw_deg), math.radians(pitch_deg)
    forward = np.array([math.sin(yaw) * math.cos(pitch), -math.sin(pitch), math.cos(yaw) * math.cos(pitch)])
    right = np.array([math.cos(yaw), 0.0, -math.sin(yaw)])
    down = np.cross(forward, right)
    rotation = np.stack([right, down, forward], axis=1)
    if abs(np.linalg.det(rotation) - 1.0) > 1e-6:
        raise RuntimeError('环视相机的旋转不是右手系')
    return rotation


def ring_name(yaw, pitch):
    return f'ring_y{yaw:03d}_p{pitch:+03d}.png'


def ring_setup(args):
    # 环视图的公共部分：视角、训练图的尺寸、眼睛的位置、朝向和俯仰
    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['review']
    cameras, images = read_dataset_model(args.gs_dir, args.dataset)
    if len(cameras) != 1:
        raise RuntimeError(f'数据集有 {len(cameras)} 个相机，环视图按共用一个相机写的')
    fov_x, fov_y = field_of_view(next(iter(cameras.values())))
    width, height = train_size(args.dataset, next(iter(images.values())).name)
    position = np.array([0.0, -float(options['eye_height_m']), 0.0])
    yaws = list(range(0, 360, int(options['yaw_step_deg'])))
    pitches = [int(value) for value in options['pitches_deg']]
    return options, fov_x, fov_y, width, height, position, yaws, pitches


def run_ring(args):
    options, fov_x, fov_y, width, height, position, yaws, pitches = ring_setup(args)
    renderer = Renderer(args.gs_dir, args.model, args.iteration)
    print(f'眼高 {options["eye_height_m"]} 米，{width}×{height}，水平视角 {math.degrees(fov_x):.1f} 度，'
          f'{len(yaws)} 个朝向 × {len(pitches)} 个俯仰', flush=True)

    thumb_width = int(options['thumb_width'])
    thumb_height = round(height * thumb_width / width)
    rows = []
    for pitch in sorted(pitches, reverse=True):
        row = []
        for yaw in yaws:
            image = renderer.render(ring_rotation(yaw, pitch), position, width, height, fov_x, fov_y)
            cv2.imwrite(os.path.join(args.out_dir, ring_name(yaw, pitch)), image)
            thumb = cv2.resize(image, (thumb_width, thumb_height), interpolation=cv2.INTER_AREA)
            label = f'yaw {yaw:03d}  pitch {pitch:+03d}'
            cv2.putText(thumb, label, (8, 24), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (0, 0, 0), 3, cv2.LINE_AA)
            cv2.putText(thumb, label, (8, 24), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 1, cv2.LINE_AA)
            row.append(thumb)
        rows.append(np.hstack(row))
    overview = os.path.join(args.out_dir, 'ring_overview.jpg')
    cv2.imwrite(overview, np.vstack(rows), [cv2.IMWRITE_JPEG_QUALITY, 90])
    print(f'写了 {len(yaws) * len(pitches)} 张环视图和 {overview}', flush=True)


def run_depth(args):
    _, fov_x, fov_y, width, height, position, yaws, pitches = ring_setup(args)
    renderer = Renderer(args.gs_dir, args.model, args.iteration)
    depths = {}
    for pitch in pitches:
        for yaw in yaws:
            depth = renderer.render_depth(ring_rotation(yaw, pitch), position, width, height, fov_x, fov_y)
            depths[os.path.splitext(ring_name(yaw, pitch))[0]] = depth.astype(np.float16)
    path = os.path.join(args.out_dir, 'ring_depth.npz')
    np.savez_compressed(path, **depths)
    values = np.concatenate([depth[depth > 0].astype(np.float32) for depth in depths.values()])
    print(f'写了 {len(depths)} 张深度到 {path}；有深度的像素里中位数 {np.median(values):.2f} 米', flush=True)


def unity_pose(camera_to_world, position):
    # Unity 的坐标是训练数据的 y 取反；相机的上方是"下"的反方向
    flip = np.array([1.0, -1.0, 1.0])
    forward = camera_to_world[:, 2] * flip
    up = -camera_to_world[:, 1] * flip
    return {
        'position_m': [round(float(value), 4) for value in position * flip],
        'forward': [round(float(value), 5) for value in forward],
        'up': [round(float(value), 5) for value in up],
        'yaw_deg': round(math.degrees(math.atan2(forward[0], forward[2])), 2),
        'pitch_deg': round(math.degrees(math.asin(max(-1.0, min(1.0, forward[1])))), 2),
    }


def run_ref(args):
    sys.path.insert(0, args.gs_dir)
    from scene.colmap_loader import qvec2rotmat

    cameras, images = read_dataset_model(args.gs_dir, args.dataset)
    matches = [image for image in images.values() if image.name == args.frame]
    if len(matches) != 1:
        raise RuntimeError(f'数据集里没有帧 {args.frame}（可能在建模或平差时去掉了）')
    image = matches[0]
    camera = cameras[image.camera_id]
    fov_x, fov_y = field_of_view(camera)
    width, height = train_size(args.dataset, image.name)
    camera_to_world = qvec2rotmat(image.qvec).T
    position = -camera_to_world @ np.array(image.tvec)

    renderer = Renderer(args.gs_dir, args.model, args.iteration)
    render = renderer.render(camera_to_world, position, width, height, fov_x, fov_y)
    half = cv2.imread(os.path.join(args.dataset, 'images_2', image.name))
    photo_edges = image_metrics.edge_map(half)
    render_edges = image_metrics.edge_map(render)
    correlation = image_metrics.correlation(photo_edges, render_edges)

    shutil.copyfile(os.path.join(args.dataset, 'images', image.name), os.path.join(args.out_dir, 'ref_photo.jpg'))
    cv2.imwrite(os.path.join(args.out_dir, 'ref_render.png'), render)
    check = np.zeros_like(half)
    check[:, :, 2] = image_metrics.normalized_edges(photo_edges)
    check[:, :, 1] = image_metrics.normalized_edges(render_edges)
    cv2.imwrite(os.path.join(args.out_dir, 'ref_check.png'), check)

    fx, fy, cx, cy = (float(value) for value in camera.params[:4])
    scale = width / camera.width
    info = {
        'frame': image.name,
        'segment': image.name.split('_')[0],
        'iteration': args.iteration,
        'photo': {'file': 'ref_photo.jpg', 'width': camera.width, 'height': camera.height,
                  'fx': fx, 'fy': fy, 'cx': cx, 'cy': cy},
        'render': {'file': 'ref_render.png', 'width': width, 'height': height,
                   'fx': fx * scale, 'fy': fy * scale, 'cx': cx * scale, 'cy': cy * scale},
        'fov_x_deg': round(math.degrees(fov_x), 3),
        'fov_y_deg': round(math.degrees(fov_y), 3),
        'colmap': {'qvec': [float(value) for value in image.qvec], 'tvec': [float(value) for value in image.tvec]},
        'unity': unity_pose(camera_to_world, position),
        'edge_correlation': round(correlation, 4),
        'check_image': 'ref_check.png：红是原图的边缘，绿是渲染图的边缘，重合处发黄',
    }
    with open(os.path.join(args.out_dir, 'ref_camera.json'), 'w', encoding='utf-8') as stream:
        json.dump(info, stream, ensure_ascii=False, indent=2)
    print(f'参考视角 {image.name}：边缘相关 {correlation:.3f}；Unity 里位置 {info["unity"]["position_m"]}，'
          f'朝向 {info["unity"]["yaw_deg"]} 度、俯仰 {info["unity"]["pitch_deg"]} 度', flush=True)


def psnr(photo, render):
    # 两张 8 位图按 0～1 的取值算，和 3DGS 训练日志里的 PSNR 同一个定义
    difference = photo.astype(np.float32) / 255.0 - render.astype(np.float32) / 255.0
    return -10.0 * math.log10(max(float((difference * difference).mean()), 1e-12))


def run_score(args):
    sys.path.insert(0, args.gs_dir)
    from scene.colmap_loader import qvec2rotmat

    cameras, images = read_dataset_model(args.gs_dir, args.dataset, args.sparse)
    renderer = Renderer(args.gs_dir, args.model, args.iteration)
    rows = []
    for image in sorted(images.values(), key=lambda item: item.name):
        fov_x, fov_y = field_of_view(cameras[image.camera_id])
        photo = cv2.imread(os.path.join(args.dataset, 'images_2', image.name))
        if photo is None:
            raise RuntimeError(f'读不出 images_2\\{image.name}')
        camera_to_world = qvec2rotmat(image.qvec).T
        render = renderer.render(camera_to_world, -camera_to_world @ np.array(image.tvec),
                                 photo.shape[1], photo.shape[0], fov_x, fov_y)
        correlation = image_metrics.correlation(image_metrics.edge_map(photo), image_metrics.edge_map(render))
        rows.append({'file': image.name, 'segment': image.name.split('_')[0], 'psnr': round(psnr(photo, render), 3),
                     'edge_correlation': round(correlation, 4)})
        if len(rows) % 200 == 0:
            print(f'{len(rows)}/{len(images)} 张', flush=True)

    with open(os.path.join(args.out_dir, 'view_scores.csv'), 'w', newline='', encoding='utf-8') as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    misplaced = [row['file'] for row in rows if row['psnr'] < args.min_psnr]
    with open(os.path.join(args.out_dir, 'misplaced_views.txt'), 'w', encoding='utf-8') as stream:
        stream.write(''.join(name + '\n' for name in misplaced))
    values = np.array([row['psnr'] for row in rows])
    print(f'{len(rows)} 张：PSNR 平均 {values.mean():.2f} dB，中位数 {np.median(values):.2f} dB，'
          f'10 分位 {np.percentile(values, 10):.2f} dB；低于 {args.min_psnr:g} dB 的 {len(misplaced)} 张', flush=True)


def main():
    parser = argparse.ArgumentParser(description='按给定相机渲染 3DGS 的训练结果')
    commands = parser.add_subparsers(dest='command', required=True)
    for name in ('ring', 'depth', 'ref', 'score'):
        command = commands.add_parser(name)
        command.add_argument('--gs-dir', required=True)
        command.add_argument('--model', required=True)
        command.add_argument('--iteration', type=int, required=True)
        command.add_argument('--dataset', required=True)
        command.add_argument('--out-dir', required=True)
        if name in ('ring', 'depth'):
            command.add_argument('--config', required=True)
        elif name == 'ref':
            command.add_argument('--frame', required=True)
        else:
            command.add_argument('--sparse', help='模型目录（默认 <数据集>\\sparse\\0）')
            command.add_argument('--min-psnr', type=float, required=True)
    args = parser.parse_args()
    if args.command == 'ring':
        run_ring(args)
    elif args.command == 'depth':
        run_depth(args)
    elif args.command == 'ref':
        run_ref(args)
    else:
        run_score(args)
    print('RENDER_VIEWS_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
