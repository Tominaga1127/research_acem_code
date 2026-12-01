"""楽曲全体の代表BPMを推定する、Unity外で実行する補助スクリプト。"""

from pathlib import Path

import librosa
import numpy as np


# 計測したい楽曲ファイルのフルパスに書き換える。
audioPath = Path(r"C:\Users\ataka\Tommy\research_acem_code\unity-code\Assets\DanceLearning\Audio\MCPM_20261124_134702.wav")


def Main():
    """楽曲をモノラルで読み込み、推定したBPMを表示する。"""
    # 相対パスや存在しないファイルは解析前に知らせる。
    if not audioPath.is_absolute():
        raise SystemExit("audioPath に楽曲ファイルのフルパスを指定してください。")
    if not audioPath.is_file():
        raise SystemExit(f"楽曲ファイルが見つかりません: {audioPath}")

    samples, sampleRate = librosa.load(audioPath, mono=True)
    tempo, beatFrames = librosa.beat.beat_track(y=samples, sr=sampleRate)
    # librosaが返すスカラーまたは1要素の配列を同じ形式にそろえる。
    bpm = np.asarray(tempo).item()

    # 拍が検出されなければ、0 BPMではなく推定できなかったことを知らせる。
    if bpm <= 0 or len(beatFrames) < 2:
        raise SystemExit("十分な拍を検出できなかったため、BPMを推定できませんでした。")

    print(f"推定BPM: {bpm:.2f}")


if __name__ == "__main__":
    Main()
