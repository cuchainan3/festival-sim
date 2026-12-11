"""几个图像度量，抽帧、参考视角核对、候选帧的可读性共用；只依赖 numpy 和 OpenCV

    sharpness(gray)            拉普拉斯方差，越大越清楚
    edge_map(bgr)              灰度 Sobel 梯度幅值再模糊，比较两张图的轮廓是否对得上
    correlation(a, b)          两张同尺寸图的皮尔逊相关系数
    normalized_edges(edges)    边缘图按 99 分位拉伸到 0～255，给人看的叠加图用
    phase_shift(ref, moved)    两张边缘图之间的整体平移（相位相关）和响应强度
    tile_shifts(ref, moved)    分块各求一次平移，看错开是整体的还是局部的
"""

import cv2
import numpy as np


def sharpness(gray):
    # 运动模糊和失焦都会让高频变少，拉普拉斯响应的方差随之变小
    return float(cv2.Laplacian(gray, cv2.CV_64F).var())


def edge_map(bgr):
    # 风格化改了颜色，但轮廓还在原处，所以比较边缘而不是像素
    gray = cv2.cvtColor(bgr, cv2.COLOR_BGR2GRAY).astype(np.float32) / 255.0
    gx = cv2.Sobel(gray, cv2.CV_32F, 1, 0, ksize=3)
    gy = cv2.Sobel(gray, cv2.CV_32F, 0, 1, ksize=3)
    return cv2.GaussianBlur(np.sqrt(gx * gx + gy * gy), (0, 0), 2.0)


def correlation(a, b):
    a = a - a.mean()
    b = b - b.mean()
    return float((a * b).sum() / (np.linalg.norm(a) * np.linalg.norm(b) + 1e-12))


def normalized_edges(edges):
    return np.clip(edges / (np.percentile(edges, 99) + 1e-12) * 255.0, 0, 255).astype(np.uint8)


def phase_shift(reference, moved):
    """moved 相对 reference 的平移 (dx, dy)（像素，正负号照 OpenCV phaseCorrelate）和响应；响应低说明两张图对不上号"""
    height, width = reference.shape[:2]
    window = cv2.createHanningWindow((width, height), cv2.CV_32F)
    (dx, dy), response = cv2.phaseCorrelate(reference.astype(np.float32), moved.astype(np.float32), window)
    return float(dx), float(dy), float(response)


def tile_shifts(reference, moved, rows=3, cols=4):
    """分 rows×cols 块，各块的 (行, 列, dx, dy, 响应)"""
    height, width = reference.shape[:2]
    tile_height, tile_width = height // rows, width // cols
    result = []
    for row in range(rows):
        for col in range(cols):
            area = (slice(row * tile_height, (row + 1) * tile_height), slice(col * tile_width, (col + 1) * tile_width))
            dx, dy, response = phase_shift(reference[area], moved[area])
            result.append((row, col, dx, dy, response))
    return result
