#!/usr/bin/env python3
"""Read the pinned SmartDoc Challenge 1 sample without extracting archive paths.

Dataset: https://doi.org/10.5281/zenodo.1230218 (CC BY 4.0). Attribution and
reproduction: docs/v2/SMARTDOC.md. Fixtures are for local benchmarking only.
"""
import argparse
import hashlib
import json
import subprocess
import tarfile
import tempfile
from pathlib import Path
from xml.etree import ElementTree as ET

SHA256 = '90d1a64f476ffe290ebbddf4337e108d471b9c25420551223f447db972844a9a'
DOCS = ('datasheet001', 'letter001', 'magazine001')
MAX_VIDEO = 22 * 1024 * 1024
MAX_XML = 1024 * 1024


def archive_entry(archive, relative_path, maximum):
    member = archive.getmember(relative_path)
    if not member.isfile() or member.size > maximum:
        raise ValueError(f'Unexpected sample entry: {relative_path}')
    with archive.extractfile(member) as stream:
        return stream.read(maximum + 1)


def prepare(source, output):
    with source.open('rb') as stream:
        if hashlib.file_digest(stream, 'sha256').hexdigest() != SHA256:
            raise ValueError('The archive is not the verified SmartDoc sample.')
    output.mkdir(parents=True, exist_ok=True)
    fixtures = []
    with tarfile.open(source, mode='r:gz') as archive, tempfile.TemporaryDirectory() as temp:
        for doc in DOCS:
            video = Path(temp) / f'{doc}.avi'
            video.write_bytes(archive_entry(archive, f'sampleDataset/input_sample/background00/{doc}.avi', MAX_VIDEO))
            data = archive_entry(archive, f'sampleDataset/input_sample_groundtruth/background00_gt/{doc}.gt.xml', MAX_XML)
            frames = ET.fromstring(data).findall('./segmentation_results/frame')
            indices = [1 + i * (len(frames) - 1) // 5 for i in range(6)]
            by_index = {int(node.get('index')): node for node in frames}
            expression = '+'.join(f'eq(n\\,{index - 1})' for index in indices)  # XML is one-based; ffmpeg is zero-based.
            pattern = Path(temp) / f'{doc}-%02d.png'
            subprocess.run(['ffmpeg', '-nostdin', '-hide_banner', '-loglevel', 'error', '-i', str(video),
                            '-vf', f'select={expression}', '-fps_mode', 'vfr', '-threads', '1', str(pattern)], check=True)
            for n, index in enumerate(indices, 1):
                filename = f'{doc}-{index:03}.png'
                (output / filename).write_bytes((Path(temp) / f'{doc}-{n:02}.png').read_bytes())
                frame = by_index[index]
                points = {point.get('name'): [float(point.get('x')), float(point.get('y'))]
                          for point in frame.findall('point')}
                if frame.get('rejected') == 'true' or set(points) != {'tl', 'tr', 'br', 'bl'}:
                    raise ValueError(f'Unexpected annotation at {doc} frame {index}')
                fixtures.append({'file': filename, 'document': doc, 'index': index,
                                 'width': 1920, 'height': 1080, 'corners': points})
    (output / 'manifest.json').write_text(json.dumps(fixtures, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('verified_archive', type=Path)
    parser.add_argument('fixture_directory', type=Path)
    args = parser.parse_args()
    prepare(args.verified_archive, args.fixture_directory)
