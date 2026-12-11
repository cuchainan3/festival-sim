"""生成 ReGS 要的参考视角，并留下检查它和参考图是否对得上的材料

两个子命令，都在 ReGS 工作副本的代码里运行（ref_view.pth 是 ReGS 的 Camera 对象，只能在能导入它的进程里生成）：

spiral（不带子命令时就是它）：flower 的参考视角
    作者示例包里的 ref_view.pth 拿不到，这里照 ReGS 自己的写法重建：
    参考视角是 120 帧螺旋路径的第 112 帧（Ref-NPR 的 data_config.json 里的 tmpl_idx_test），
    位姿取 ReGS utils/pose_utils.py 的 generate_spiral_path，视场角沿用训练相机，分辨率是原图的 1/4，
    和 ReGS render.py 渲染螺旋路径时的相机构造一致。
    输出到 --ref-dir：
        ref_view.pth      整个 Camera 对象，train_ref.py 用 torch.load 读
        ref_view.png      这个视角下 3DGS 的 diffuse_render 渲染图（ReGS 风格化时的内容图）
        flower_blue.png   参考图原样拷贝，train_ref.py 的 --ref_img 指向它
        align_overlay.png 参考图和渲染图各半叠加
        align_edges.png   参考图的边缘画红、渲染图的边缘画绿，重合处是黄
        align_scores.json 螺旋路径每一帧和参考图的边缘相关，参考视角上两张边缘图的整体错位（像素）；
                          对不对得上由 check_flower.py ref-view 判断
    用法：python make_ref_view.py [spiral] [--data-root 数据目录] [各路径的覆盖参数]

frame：数据集里一张帧自己的相机（B311）
    参考图就画在这张照片上；相机用 ReGS 的 loadCam 按 --resolution 建，内参和宽高与训练相机同一套算法
    （train_ref.py 把参考图变换到别的视角时，要求参考相机和训练相机一样）。
    输出到 --out-dir：ref_view.pth、ref_view.png（同上），ref_view.json（帧名、宽高、分辨率、检查点的路径、大小和修改时间，
    风格化前由 check_b311.py regs-ref 核对）
    用法：python make_ref_view.py frame --regs-dir <ReGS 工作副本> --dataset <数据集> --images <图片目录的完整路径>
            --frame <帧名> --resolution <ReGS 的 -r> --checkpoint <3DGS 检查点> --out-dir <输出目录>

通过时最后一行打印 MAKE_REF_VIEW_DONE。
"""

import argparse
import json
import os
import shutil
import sys

import numpy as np

from image_metrics import correlation, edge_map, normalized_edges

SPIRAL_FRAMES = 120
# ReGS 的 utils/camera_utils.py 把训练相机写死为原图的 1/4
RESOLUTION_DIVISOR = 4
REF_NAME = 'flower_blue.png'


def parse_args(argv):
    parser = argparse.ArgumentParser(description='生成 ReGS 的参考视角和对齐检查的材料')
    commands = parser.add_subparsers(dest='command', required=True)

    spiral = commands.add_parser('spiral', help='flower：螺旋路径上的一帧')
    spiral.add_argument('--data-root', default=os.environ.get('SCENE_DATA_ROOT'), help='数据目录（默认取 SCENE_DATA_ROOT）')
    spiral.add_argument('--regs-dir', help='ReGS 工作副本（默认 <数据目录>\\work\\ReGS）')
    spiral.add_argument('--source', help='LLFF flower（默认 <数据目录>\\data\\flower_llff）')
    spiral.add_argument('--checkpoint', help='3DGS 检查点（默认 <数据目录>\\output\\3dgs\\flower\\chkpnt30000.pth）')
    spiral.add_argument('--style', help='参考图（默认 <数据目录>\\data\\ref_case\\flower_blue\\style_blue_flower.png）')
    spiral.add_argument('--ref-dir', help='输出目录（默认 <数据目录>\\data\\refs\\flower）')
    spiral.add_argument('--spiral-index', type=int, help='参考视角在螺旋路径上的帧号（默认取参考图旁 data_config.json 的 tmpl_idx_test）')
    spiral.add_argument('--spiral-frames', type=int, default=SPIRAL_FRAMES)

    frame = commands.add_parser('frame', help='数据集里一张帧自己的相机')
    frame.add_argument('--regs-dir', required=True)
    frame.add_argument('--dataset', required=True, help='带 sparse\\0 的数据集目录')
    frame.add_argument('--images', required=True, help='图片目录的完整路径（ReGS 的 -i）')
    frame.add_argument('--frame', required=True, help='帧的文件名，例如 0652_00263.jpg')
    frame.add_argument('--resolution', type=int, required=True, help='ReGS 的 -r：训练图是 --images 里的图缩小几倍')
    frame.add_argument('--checkpoint', required=True)
    frame.add_argument('--out-dir', required=True)

    # 不带子命令时照原来的用法当作 spiral
    if not argv or argv[0] not in ('spiral', 'frame', '-h', '--help'):
        argv = ['spiral'] + list(argv)
    args = parser.parse_args(argv)
    if args.command == 'spiral':
        fill_spiral_defaults(parser, args)
    return args


def fill_spiral_defaults(parser, args):
    if not args.data_root and not all((args.regs_dir, args.source, args.checkpoint, args.style, args.ref_dir)):
        parser.error('没有数据目录：先加载 scene_env.ps1（设 SCENE_DATA_ROOT），或给 --data-root')
    root = args.data_root or ''
    args.regs_dir = args.regs_dir or os.path.join(root, 'work', 'ReGS')
    args.source = args.source or os.path.join(root, 'data', 'flower_llff')
    args.checkpoint = args.checkpoint or os.path.join(root, 'output', '3dgs', 'flower', 'chkpnt30000.pth')
    args.style = args.style or os.path.join(root, 'data', 'ref_case', 'flower_blue', 'style_blue_flower.png')
    args.ref_dir = args.ref_dir or os.path.join(root, 'data', 'refs', 'flower')
    if args.spiral_index is None:
        with open(os.path.join(os.path.dirname(args.style), 'data_config.json'), encoding='utf-8') as stream:
            args.spiral_index = int(json.load(stream)['tmpl_idx_test'])


def to_bgr(image):
    # 和 torchvision.utils.save_image 一样的取整：乘 255 加 0.5 再截断
    array = image.clamp(0, 1).mul(255).add(0.5).clamp(0, 255).byte().permute(1, 2, 0).cpu().numpy()
    return np.ascontiguousarray(array[..., ::-1])


def load_gaussians(checkpoint):
    # 读入的方式和 train_ref.py 相同，渲染用的高斯就是风格化开始时 ReGS 看到的
    from argparse import ArgumentParser

    import torch
    from arguments import OptimizationParams, PipelineParams
    from scene import GaussianModel

    parser = ArgumentParser()
    optimization = OptimizationParams(parser)
    pipeline = PipelineParams(parser)
    parsed = parser.parse_args([])
    model_params, iteration = torch.load(checkpoint, weights_only=False)
    gaussians = GaussianModel(3)
    gaussians.restore_for_sty(model_params, optimization.extract(parsed))
    return gaussians, pipeline.extract(parsed), iteration


def run_spiral(args):
    # 只导入 ReGS 的包：它和原版 3DGS 的包同名
    sys.path.insert(0, args.regs_dir)
    import cv2
    import torch
    from gaussian_renderer import diffuse_render
    from scene.cameras import Camera
    from scene.dataset_readers import readColmapSceneInfo
    from utils.pose_utils import generate_spiral_path

    # 视场角和分辨率取训练相机，和 render.py 渲染螺旋路径时一样；LLFF 的相机共用一套内参
    info = readColmapSceneInfo(args.source, None, True)
    first = info.train_cameras[0]
    width, height = round(first.width / RESOLUTION_DIVISOR), round(first.height / RESOLUTION_DIVISOR)
    poses = generate_spiral_path(np.load(os.path.join(args.source, 'poses_bounds.npy')), args.spiral_frames)
    if not 0 <= args.spiral_index < len(poses):
        raise RuntimeError(f'帧号 {args.spiral_index} 不在螺旋路径的 {len(poses)} 帧里')

    def make_camera(pose, image, name):
        # generate_spiral_path 给的是世界到相机的矩阵，R、T 的取法照 render.py 的 render_video
        return Camera(colmap_id=-1, R=pose[:3, :3].T, T=pose[:3, 3], FoVx=first.FovX, FoVy=first.FovY,
                      image=image, gt_alpha_mask=None, image_name=name, uid=-1, data_device='cuda')

    gaussians, pipe, iteration = load_gaussians(args.checkpoint)
    background = torch.zeros(3, dtype=torch.float32, device='cuda')
    print(f'3DGS 检查点：第 {iteration} 次迭代，{gaussians.get_xyz.shape[0]} 个高斯；相机 {width}×{height}')

    style = cv2.imread(args.style)
    if style is None:
        raise RuntimeError(f'读不出参考图：{args.style}')
    if style.shape[:2] != (height, width):
        print(f'参考图是 {style.shape[1]}×{style.shape[0]}，按 train_ref.py 的做法缩放到 {width}×{height} 再比较')
        style = cv2.resize(style, (width, height), interpolation=cv2.INTER_LINEAR)
    style_edges = edge_map(style)

    blank = torch.zeros((3, height, width), dtype=torch.float32)
    scores = []
    with torch.no_grad():
        for index, pose in enumerate(poses):
            camera = make_camera(pose, blank, f'spiral_{index:03d}')
            image = diffuse_render(camera, gaussians, pipe, background)['render'].clamp(0, 1)
            bgr = to_bgr(image)
            scores.append(correlation(edge_map(bgr), style_edges))
            if index == args.spiral_index:
                ref_image, ref_bgr, ref_edges = image, bgr, edge_map(bgr)

    os.makedirs(args.ref_dir, exist_ok=True)
    ref_camera = make_camera(poses[args.spiral_index], ref_image.cpu(), 'ref_view')
    torch.save(ref_camera, os.path.join(args.ref_dir, 'ref_view.pth'))
    cv2.imwrite(os.path.join(args.ref_dir, 'ref_view.png'), ref_bgr)
    shutil.copyfile(args.style, os.path.join(args.ref_dir, REF_NAME))

    cv2.imwrite(os.path.join(args.ref_dir, 'align_overlay.png'), cv2.addWeighted(style, 0.5, ref_bgr, 0.5, 0))
    edges = np.zeros_like(style)
    edges[..., 2] = normalized_edges(style_edges)
    edges[..., 1] = normalized_edges(ref_edges)
    cv2.imwrite(os.path.join(args.ref_dir, 'align_edges.png'), edges)

    # 相位相关求两张边缘图的整体平移（参考图相对渲染图，正负号照 OpenCV phaseCorrelate 的约定），只记录、不作判据
    window = cv2.createHanningWindow((width, height), cv2.CV_32F)
    (shift_x, shift_y), _ = cv2.phaseCorrelate(ref_edges.astype(np.float32), style_edges.astype(np.float32), window)

    best = int(np.argmax(scores))
    rank = 1 + sum(1 for score in scores if score > scores[args.spiral_index])
    with open(os.path.join(args.ref_dir, 'align_scores.json'), 'w', encoding='utf-8') as stream:
        json.dump({'spiral_frames': len(poses), 'spiral_index': args.spiral_index, 'best_index': best,
                   'shift_px': [round(shift_x, 2), round(shift_y, 2)],
                   'scores': [round(score, 4) for score in scores]}, stream, indent=1)
    top = sorted(range(len(scores)), key=lambda i: scores[i], reverse=True)[:5]
    print('边缘相关最高的五帧：' + '，'.join(f'{i}（{scores[i]:.3f}）' for i in top))
    print(f'第 {args.spiral_index} 帧（参考视角）{scores[args.spiral_index]:.3f}，排第 {rank}；中位数 {float(np.median(scores)):.3f}')
    print(f'参考视角上两张边缘图的整体错位：横 {shift_x:.2f} 像素，竖 {shift_y:.2f} 像素')
    print(f'输出在 {args.ref_dir}')


def run_frame(args):
    sys.path.insert(0, args.regs_dir)
    from argparse import Namespace

    import cv2
    import torch
    from gaussian_renderer import diffuse_render
    from scene.dataset_readers import readColmapSceneInfo
    from utils.camera_utils import loadCam

    # 和 train_ref.py 读数据集的方式一样（不分训练、测试）；ReGS 的帧名去掉了扩展名
    info = readColmapSceneInfo(args.dataset, args.images, False)
    name = os.path.splitext(args.frame)[0]
    matches = [camera for camera in info.train_cameras if camera.image_name == name]
    if len(matches) != 1:
        raise RuntimeError(f'数据集里找到 {len(matches)} 张 {args.frame}')
    # 训练时 loadCam 按 -r 缩小；这里给同样的分辨率，相机的宽高、视场角就和训练相机一样算出来
    camera = loadCam(Namespace(resolution=args.resolution, data_device='cuda'), -1, matches[0], 1.0)
    width, height = camera.image_width, camera.image_height

    gaussians, pipe, iteration = load_gaussians(args.checkpoint)
    background = torch.zeros(3, dtype=torch.float32, device='cuda')
    print(f'3DGS 检查点：第 {iteration} 次迭代，{gaussians.get_xyz.shape[0]} 个高斯；参考视角 {args.frame}，{width}×{height}')
    with torch.no_grad():
        image = diffuse_render(camera, gaussians, pipe, background)['render'].clamp(0, 1)
    # 和 flower 一样：相机的 original_image 换成风格化前的渲染图（train_ref.py 也会用 ref_view.png 覆盖它）
    camera.original_image = image

    os.makedirs(args.out_dir, exist_ok=True)
    torch.save(camera, os.path.join(args.out_dir, 'ref_view.pth'))
    cv2.imwrite(os.path.join(args.out_dir, 'ref_view.png'), to_bgr(image))
    stat = os.stat(args.checkpoint)
    record = {
        'frame': args.frame,
        'width': width,
        'height': height,
        'resolution': args.resolution,
        'images': os.path.abspath(args.images),
        'checkpoint': os.path.abspath(args.checkpoint),
        'checkpoint_size': stat.st_size,
        'checkpoint_mtime': int(stat.st_mtime),
        'gaussians': int(gaussians.get_xyz.shape[0]),
    }
    with open(os.path.join(args.out_dir, 'ref_view.json'), 'w', encoding='utf-8') as stream:
        json.dump(record, stream, ensure_ascii=False, indent=2)
    print(f'输出在 {args.out_dir}')


def main():
    args = parse_args(sys.argv[1:])
    if args.command == 'spiral':
        run_spiral(args)
    else:
        run_frame(args)
    print('MAKE_REF_VIEW_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
