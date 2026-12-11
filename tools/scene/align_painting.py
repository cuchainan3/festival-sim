"""把组员的参考图对准照片，由 run_b311.ps1 -Step stylize 在检查参考图之前调用

参考图是在参考视角的照片上画的；AI 画图或手工校正之后常有整体的拉伸和平移（第一张圣诞图横向宽了约 0.5%，
左边对齐、右边错开）。这里在边缘图上用 ECC 由粗到细估一个仿射变换（平移、缩放、轻微旋转和错切），
把参考图变形回去对准照片。只用仿射、不逐点变形：画里改过的东西不会被"对"回照片的样子。

用法：python align_painting.py --config b311.json --painting <参考图> --photo <ref_photo.jpg> --out-dir <输出目录>
输出到 --out-dir：
    painting_aligned.png  对齐后的参考图，尺寸和原图一样；变换几乎是恒等时就是原图（转成 PNG）
    painting_align.json   变换矩阵（参考图的像素坐标：对齐后 → 原图）、照片像素计的最大位移、各级的 ECC 相关、
                          对齐前后在训练尺寸上的分块平移
最大位移超过 stylize.max_align_displacement_px（照片像素）时失败：那多半不是拉伸，是画错了地方，要人看。
通过时最后一行打印 ALIGN_PAINTING_DONE。
"""

import argparse
import json
import os
import sys

import cv2
import numpy as np

import image_metrics

# 由粗到细的工作宽度：照片的 1/4、一半（一半就是训练尺寸）
WORK_DIVISORS = (4, 2)
# 变换在整幅图上的最大位移不到这么多照片像素时，原样用，不重采样
IDENTITY_PX = 0.5


def edges_at(image, width, height, blur):
    small = cv2.resize(image, (width, height), interpolation=cv2.INTER_AREA)
    edges = image_metrics.edge_map(small)
    # 再模糊一些，ECC 能从更远的地方收敛过来
    return cv2.GaussianBlur(edges, (0, 0), blur) if blur > 0 else edges


def rescale(matrix, from_size, to_size):
    # 仿射矩阵从一种尺寸的像素坐标换到另一种：S · M · S⁻¹，S 是两种尺寸之间的缩放
    sx, sy = to_size[0] / from_size[0], to_size[1] / from_size[1]
    scale = np.diag([sx, sy, 1.0])
    full = np.vstack([matrix, [0.0, 0.0, 1.0]])
    return (scale @ full @ np.linalg.inv(scale))[:2]


def max_displacement(matrix, width, height):
    # 四个角和中心上，对齐后的点在原图里挪了多远（像素）
    points = np.array([[0, 0], [width - 1, 0], [0, height - 1], [width - 1, height - 1], [width / 2, height / 2]], np.float64)
    moved = points @ matrix[:, :2].T + matrix[:, 2]
    return float(np.max(np.linalg.norm(moved - points, axis=1)))


def tiles(photo, painting, width, height):
    reference = edges_at(photo, width, height, 0)
    moved = edges_at(painting, width, height, 0)
    return [{'row': row, 'col': col, 'dx': round(dx, 2), 'dy': round(dy, 2), 'response': round(response, 3)}
            for row, col, dx, dy, response in image_metrics.tile_shifts(reference, moved)]


def describe(rows):
    return '；'.join(f'({row["dx"]:+.1f},{row["dy"]:+.1f})' for row in rows)


def main():
    parser = argparse.ArgumentParser(description='把参考图对准照片')
    parser.add_argument('--config', required=True)
    parser.add_argument('--painting', required=True)
    parser.add_argument('--photo', required=True)
    parser.add_argument('--out-dir', required=True)
    args = parser.parse_args()
    with open(args.config, encoding='utf-8') as stream:
        options = json.load(stream)['stylize']

    painting = cv2.imread(args.painting, cv2.IMREAD_COLOR)
    photo = cv2.imread(args.photo, cv2.IMREAD_COLOR)
    if painting is None or photo is None:
        raise RuntimeError('读不出参考图或照片')
    painted_size = (painting.shape[1], painting.shape[0])
    photo_size = (photo.shape[1], photo.shape[0])
    train_size = (round(photo_size[0] / 2), round(photo_size[1] / 2))

    # ECC 找的是"照片坐标 → 参考图坐标"的仿射：参考图在变换后的位置上和照片对得最好
    matrix = np.eye(2, 3, dtype=np.float32)
    previous = None
    levels = []
    criteria = (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 300, 1e-7)
    for divisor in WORK_DIVISORS:
        size = (round(photo_size[0] / divisor), round(photo_size[1] / divisor))
        if previous is not None:
            matrix = rescale(matrix, previous, size).astype(np.float32)
        template = edges_at(photo, size[0], size[1], 2.0)
        moved = edges_at(painting, size[0], size[1], 2.0)
        try:
            cc, matrix = cv2.findTransformECC(template, moved, matrix, cv2.MOTION_AFFINE, criteria, None, 5)
        except cv2.error as error:
            raise RuntimeError(f'{size[0]}×{size[1]} 上的 ECC 没有收敛，参考图可能和照片差得太多：{error}')
        levels.append({'size': list(size), 'ecc_correlation': round(float(cc), 4)})
        print(f'{size[0]}×{size[1]}：ECC 相关 {cc:.4f}', flush=True)
        previous = size

    # 换到参考图自己的像素坐标；位移按照片像素报
    painted_matrix = rescale(matrix.astype(np.float64), previous, painted_size)
    displacement = max_displacement(painted_matrix, *painted_size) * photo_size[0] / painted_size[0]
    print('仿射矩阵（参考图像素，对齐后 → 原图）：' + ' '.join(f'{value:+.5f}' for value in painted_matrix.ravel()))
    print(f'最大位移 {displacement:.2f} 个照片像素（上限 {options["max_align_displacement_px"]}）')
    if displacement > options['max_align_displacement_px']:
        raise RuntimeError(f'对齐要挪 {displacement:.1f} 个像素，超过上限 {options["max_align_displacement_px"]}：'
                           '多半不是整体拉伸，是画的位置不对，先人看')

    copied = displacement < IDENTITY_PX
    if copied:
        aligned = painting
    else:
        # 对齐后的每个像素到原图里取：WARP_INVERSE_MAP；边缘外推，不留黑边（黑边会被当成要学的颜色）
        aligned = cv2.warpAffine(painting, painted_matrix, painted_size, flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP,
                                 borderMode=cv2.BORDER_REPLICATE)
    os.makedirs(args.out_dir, exist_ok=True)
    cv2.imwrite(os.path.join(args.out_dir, 'painting_aligned.png'), aligned)

    before = tiles(photo, painting, *train_size)
    after = tiles(photo, aligned, *train_size)
    print('对齐前的分块平移（训练尺寸）：' + describe(before))
    print('对齐后的分块平移（训练尺寸）：' + describe(after))
    record = {
        'painting': os.path.abspath(args.painting),
        'matrix': [[round(float(value), 7) for value in row] for row in painted_matrix],
        'max_displacement_px': round(displacement, 3),
        'copied_without_warp': copied,
        'levels': levels,
        'tiles_before': before,
        'tiles_after': after,
    }
    with open(os.path.join(args.out_dir, 'painting_align.json'), 'w', encoding='utf-8') as stream:
        json.dump(record, stream, ensure_ascii=False, indent=2)
    print('ALIGN_PAINTING_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
