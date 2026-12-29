KEY = bytes([0xFC, 0xCF, 0xAB])
rows = [
    "C1 A8 05 01 02 03 94 A0 D8 88 E1 CE 84 AE C6 8C",
    "A3 CE D2 AC C4 91 CF AB FC CF AB FC CF AB FC CF",
    "AB FC CF AB FC CF AB FC CF AB FC CF AB FC CF AB",
    "FC CF AB FC CF AB FC CF AB FC CF AB FC CF AB FC",
    "CF AB FC CF AB FC CF AB FC CF AB FC CF AB FC CF",
    "AB FC CF AB FC CF AB FC CF AB FC CF AB FC CF AB",
    "FC CF AB FC CF AB FC CF AB FC 49 08 90 A0 CC 95",
    "A1 DE 8F AA D9 FC CF AB FC CF AB FC CF AB FC CF",
    "8C AE D8 8F BA D8 99 BD AB FC CF AB FC CF AB FC",
    "CF AB FC CF 93 BB C3 99 BD 85 98 AE DF FC CF AB",
    "FC CF AB FC CF AB FC CF",
]
frame = bytes(int(x, 16) for r in rows for x in r.split())
print('frame len', len(frame), ' byte[1]=%#x' % frame[1])
body = frame[6:]
print('body len', len(body))
for i, (o, n) in enumerate([(0, 100), (102, 20), (122, 20), (142, 20)]):
    d = bytes(v ^ KEY[j % 3] for j, v in enumerate(body[o:o + n]))
    print('seg%d body[%3d..%3d] -> %r' % (i, o, o + n - 1, d))
print('body[100..101] 明文 u16LE =', int.from_bytes(body[100:102], 'little'))
print()
print('body[0..140] 中非 key 重复的位置（证明正文确实被真实数据覆盖）:')
pure = bytes(KEY[i % 3] for i in range(len(body)))
diff = [i for i in range(len(body)) if body[i] != pure[i]]
print('  与"纯 key 循环"不同的字节数:', len(diff), '/', len(body))
print('  不同区间:', end=' ')
rng = []
for i in diff:
    if rng and i == rng[-1][1] + 1:
        rng[-1] = (rng[-1][0], i)
    else:
        rng.append((i, i))
print(' '.join('%d..%d' % r for r in rng))
