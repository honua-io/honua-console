const SHA256_K = new Uint32Array([
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
]);

const SHA256_INIT = [
    0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
    0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
];

const MIN_CHUNK_BYTES = 65536;
const DEFAULT_CHUNK_BYTES = 1024 * 1024;
const MAX_CHUNK_BYTES = 8 * 1024 * 1024;

function rotateRight(value, amount) {
    return (value >>> amount) | (value << (32 - amount));
}

function expandSchedule(block) {
    const words = new Uint32Array(64);
    const view = new DataView(block.buffer, block.byteOffset, block.byteLength);
    for (let i = 0; i < 16; i++) words[i] = view.getUint32(i * 4, false);
    for (let i = 16; i < 64; i++) {
        const w15 = words[i - 15];
        const w2 = words[i - 2];
        const s0 = rotateRight(w15, 7) ^ rotateRight(w15, 18) ^ (w15 >>> 3);
        const s1 = rotateRight(w2, 17) ^ rotateRight(w2, 19) ^ (w2 >>> 10);
        words[i] = (words[i - 16] + s0 + words[i - 7] + s1) >>> 0;
    }
    return words;
}

function compress(state, block) {
    const words = expandSchedule(block);
    let [a, b, c, d, e, f, g, h] = state;
    for (let i = 0; i < 64; i++) {
        const s1 = rotateRight(e, 6) ^ rotateRight(e, 11) ^ rotateRight(e, 25);
        const ch = (e & f) ^ (~e & g);
        const temp1 = (h + s1 + ch + SHA256_K[i] + words[i]) >>> 0;
        const s0 = rotateRight(a, 2) ^ rotateRight(a, 13) ^ rotateRight(a, 22);
        const maj = (a & b) ^ (a & c) ^ (b & c);
        const temp2 = (s0 + maj) >>> 0;
        h = g; g = f; f = e; e = (d + temp1) >>> 0;
        d = c; c = b; b = a; a = (temp1 + temp2) >>> 0;
    }
    return new Uint32Array([
        (state[0] + a) >>> 0, (state[1] + b) >>> 0, (state[2] + c) >>> 0, (state[3] + d) >>> 0,
        (state[4] + e) >>> 0, (state[5] + f) >>> 0, (state[6] + g) >>> 0, (state[7] + h) >>> 0,
    ]);
}

function createHasher() {
    let state = new Uint32Array(SHA256_INIT);
    const block = new Uint8Array(64);
    let buffered = 0;
    const consume = (bytes) => {
        let offset = 0;
        while (offset < bytes.length) {
            if (buffered === 0 && bytes.length - offset >= 64) {
                state = compress(state, bytes.subarray(offset, offset + 64));
                offset += 64;
                continue;
            }
            const count = Math.min(64 - buffered, bytes.length - offset);
            block.set(bytes.subarray(offset, offset + count), buffered);
            offset += count;
            buffered += count;
            if (buffered === 64) {
                state = compress(state, block);
                buffered = 0;
            }
        }
    };
    const digest = (totalBytes) => {
        const padding = new Uint8Array(buffered < 56 ? 64 - buffered : 128 - buffered);
        padding[0] = 0x80;
        const view = new DataView(padding.buffer);
        view.setUint32(padding.length - 8, Math.floor(totalBytes / 0x20000000), false);
        view.setUint32(padding.length - 4, (totalBytes % 0x20000000) * 8, false);
        consume(padding);
        return Array.from(state, (word) => word.toString(16).padStart(8, '0')).join('');
    };
    return { consume, digest };
}

export async function hashDatasetImportFile(file, options = {}) {
    const chunkBytes = options.chunkBytes ?? DEFAULT_CHUNK_BYTES;
    if (!Number.isSafeInteger(chunkBytes) || chunkBytes < MIN_CHUNK_BYTES || chunkBytes > MAX_CHUNK_BYTES) {
        throw new RangeError('chunkBytes must be an integer between 64 KiB and 8 MiB.');
    }
    if (!file || !Number.isSafeInteger(file.size) || file.size < 0) {
        throw new RangeError('File size must be a nonnegative safe integer.');
    }
    const hasher = createHasher();
    options.signal?.throwIfAborted();
    options.onProgress?.(0, file.size);
    for (let offset = 0; offset < file.size; offset += chunkBytes) {
        options.signal?.throwIfAborted();
        const expected = Math.min(chunkBytes, file.size - offset);
        const slice = file.slice(offset, offset + expected);
        if (slice.size !== expected) throw new Error('File slice length changed during hashing.');
        const bytes = new Uint8Array(await slice.arrayBuffer());
        options.signal?.throwIfAborted();
        if (bytes.length !== expected) throw new Error('File read was truncated or exceeded its declared length.');
        hasher.consume(bytes);
        options.onProgress?.(offset + bytes.length, file.size);
    }
    options.signal?.throwIfAborted();
    return hasher.digest(file.size);
}
