"""把组员的参考图对准照片，由 run_b311.ps1 -Step stylize 在检查参考图之前调用

参考图是在参考视角的照片上画的；AI 画图或手工校正之后常有整体的拉伸和平移（第一张圣诞图横向宽了约 0.5%，
左边对齐、右边错开）。这里在训练尺寸上把画面分成 6×8 块，各块用相位相关量参考图相对照片挪了多少，
按各块的响应加权拟合一个仿射变换（平移、缩放、轻微旋转和错切），变形后再量、再拟合，几轮后收敛。
相位相关只认最突出的结构，画里新添的纹理和色块不容易把它带偏；只用仿射、不逐点变形，画里改过的东西不会被"对"回照片的样子。

用法：python align_painting.py --config b311.json --painting <参考图> --photo <ref_photo.jpg> --out-dir <输出目录>
输出到 --out-dir：
    painting_aligned.png  对齐后的参考图，尺寸和原图一样；变换几乎是恒等时就是原图（转成 PNG）
    painting_align.json   变换矩阵（参考图的像素坐标：对齐后 → 原图）、照片像素计的最大位移、每轮参与的块数和残差、
                          对齐前后在训练尺寸上的分块平移（3×4，和 check_b311.py painting 一样）
对得上号的块太少、或者最大位移超过 stylize.max_align_displacement_px（照片像素）时失败：那多半不是拉伸，是画错了地方，要人看。
通过时最后一行打印 ALIGN_PAINTING_DONE。
"""

import argparse
import json
import os
import sys

import cv2
import numpy as np

import image_metrics

GRID = (6, 8)
ROUNDS = 5
MIN_TILES = 12
# 一轮的修正在整幅图上不到这么多像素（训练尺寸）就停
CONVERGED_PX = 0.05
# 变换在整幅图上的最大位移不到这么多照片像素时，原样用，不重采样
IDENTITY_PX = 0.5


def to3(matrix):
    return np.vstack([matrix, [0.0, 0.0, 1.0]])


def rescale(matrix, from_size, to_size):
    # 仿射矩阵从一种尺寸的像素坐标换到另一种：S · M · S⁻¹，S 是两种尺寸之间的缩放
    scale = np.diag([to_size[0] / from_size[0], to_size[1] / from_size[1], 1.0])
    return (scale @ to3(matrix) @ np.linalg.inv(scale))[:2]


def max_displacement(matrix, width, height):
    # 四个角和中心上，对齐后的点在原图里挪了多远（像素）
    points = np.array([[0, 0], [width - 1, 0], [0, height - 1], [width - 1, height - 1], [width / 2, height / 2]], np.float64)
    moved = points @ matrix[:, :2].T + matrix[:, 2]
    return float(np.max(np.linalg.norm(moved - points, axis=1)))


def warp(image, matrix, size):
    # 对齐后的每个像素到原图里取：WARP_INVERSE_MAP；边缘外推，不留黑边（黑边会被当成要学的颜色）
    return cv2.warpAffine(image, matrix, size, flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_REPLICATE)


def tile_rows(photo_edges, image, grid):
    rows = image_metrics.tile_shifts(photo_edges, image_metrics.edge_map(image), *grid)
    return [{'row': row, 'col': col, 'dx': round(dx, 2), 'dy': round(dy, 2), 'response': round(response, 3)}
            for row, col, dx, dy, response in rows]


def describe(rows):
    return '；'.join(f'({row["dx"]:+.1f},{row["dy"]:+.1f})' for row in rows)


def fit_round(photo_edges, painting, matrix, size, min_response):
    # 量一次各块的平移 d：对齐后的图在块中心 c 处的内容出现在 c + d，所以照片上的 c 该取原图里 M(c + d) 的颜色；
    # 拟合仿射 A ≈ (c ↦ c + d)，新的 M = M ∘ A
    rows = image_metrics.tile_shifts(photo_edges, image_metrics.edge_map(warp(painting, matrix, size)), *GRID)
    tile_height, tile_width = size[1] // GRID[0], size[0] // GRID[1]
    used = [(row, col, dx, dy, response) for row, col, dx, dy, response in rows if response >= min_response]
    if len(used) < MIN_TILES:
        raise RuntimeError(f'{GRID[0] * GRID[1]} 块里只有 {len(used)} 块和照片对得上号（响应不低于 {min_response}），'
                           '参考图可能画错了位置或改得太多，先人看')
    centers = np.array([[(col + 0.5) * tile_width, (row + 0.5) * tile_height] for row, col, _, _, _ in used])
    targets = centers + np.array([[dx, dy] for _, _, dx, dy, _ in used])
    weights = np.sqrt(np.array([response for *_, response in used]))[:, None]
    design = np.hstack([centers, np.ones((len(used), 1))])
    solution, *_ = np.linalg.lstsq(design * weights, targets * weights, rcond=None)
    update = solution.T
    residual = np.linalg.norm(design @ solution - targets, axis=1)
    return (to3(matrix) @ to3(update))[:2], update, len(used), float(np.median(residual))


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
    # 在训练尺寸（照片的一半）上量和拟合
    size = (round(photo_size[0] / 2), round(photo_size[1] / 2))
    photo_small = cv2.resize(photo, size, interpolation=cv2.INTER_AREA)
    painting_small = cv2.resize(painting, size, interpolation=cv2.INTER_AREA)
    photo_edges = image_metrics.edge_map(photo_small)

    matrix = np.eye(2, 3)
    rounds = []
    for index in range(ROUNDS):
        matrix, update, used, residual = fit_round(photo_edges, painting_small, matrix, size, options['min_tile_response'])
        change = max_displacement(update, *size)
        rounds.append({'tiles_used': used, 'median_residual_px': round(residual, 3), 'update_px': round(change, 3)})
        print(f'第 {index + 1} 轮：{used} 块参与，拟合残差中位数 {residual:.2f} 像素，这一轮修正 {change:.2f} 像素', flush=True)
        if change < CONVERGED_PX:
            break

    # 换到参考图自己的像素坐标；位移按照片像素报
    painted_matrix = rescale(matrix, size, painted_size)
    displacement = max_displacement(painted_matrix, *painted_size) * photo_size[0] / painted_size[0]
    print('仿射矩阵（参考图像素，对齐后 → 原图）：' + ' '.join(f'{value:+.5f}' for value in painted_matrix.ravel()))
    print(f'最大位移 {displacement:.2f} 个照片像素（上限 {options["max_align_displacement_px"]}）')
    if displacement > options['max_align_displacement_px']:
        raise RuntimeError(f'对齐要挪 {displacement:.1f} 个像素，超过上限 {options["max_align_displacement_px"]}：'
                           '多半不是整体拉伸，是画的位置不对，先人看')

    copied = displacement < IDENTITY_PX
    aligned = painting if copied else warp(painting, painted_matrix, painted_size)
    os.makedirs(args.out_dir, exist_ok=True)
    cv2.imwrite(os.path.join(args.out_dir, 'painting_aligned.png'), aligned)

    before = tile_rows(photo_edges, painting_small, (3, 4))
    after = tile_rows(photo_edges, cv2.resize(aligned, size, interpolation=cv2.INTER_AREA), (3, 4))
    print('对齐前的分块平移（训练尺寸）：' + describe(before))
    print('对齐后的分块平移（训练尺寸）：' + describe(after))
    record = {
        'painting': os.path.abspath(args.painting),
        'matrix': [[round(float(value), 7) for value in row] for row in painted_matrix],
        'max_displacement_px': round(displacement, 3),
        'copied_without_warp': copied,
        'rounds': rounds,
        'tiles_before': before,
        'tiles_after': after,
    }
    with open(os.path.join(args.out_dir, 'painting_align.json'), 'w', encoding='utf-8') as stream:
        json.dump(record, stream, ensure_ascii=False, indent=2)
    print('ALIGN_PAINTING_DONE')
    return 0


if __name__ == '__main__':
    sys.exit(main())
