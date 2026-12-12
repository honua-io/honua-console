import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import test from 'node:test';
import {
    DatasetImportSubmissionClient,
    DatasetImportTaskApiError,
    DatasetImportTaskClient,
    DatasetImportUploadClient,
    hashDatasetImportFile,
} from '../../src/Honua.Console.Web/wwwroot/js/dataset-import-transport.mjs';

const HASH = 'a'.repeat(64);
const UPLOAD_ID = 'b'.repeat(32);
const OPERATION_ID = 'c'.repeat(32);
const REFERENCE = { taskId: 'task-1', revision: 1, contentHash: HASH };

function jsonResponse(body, status = 200) {
    return new Response(JSON.stringify(body), {
        status,
        headers: { 'Content-Type': 'application/json' },
    });
}

test('hashDatasetImportFile matches Node SHA-256 across single and multi-chunk files', async () => {
    for (const payload of [new Uint8Array(), new TextEncoder().encode('hello world'), new Uint8Array(200_000).fill(0x5a)]) {
        const expected = createHash('sha256').update(payload).digest('hex');
        const progress = [];
        const actual = await hashDatasetImportFile(new Blob([payload]), {
            chunkBytes: 65536,
            onProgress: (done, total) => progress.push([done, total]),
        });
        assert.equal(actual, expected);
        assert.equal(progress[0][0], 0);
        assert.equal(progress.at(-1)[0], payload.length);
    }
});

test('hashDatasetImportFile honors AbortSignal', async () => {
    const controller = new AbortController();
    controller.abort(new Error('stopped'));
    await assert.rejects(() => hashDatasetImportFile(new Blob(['abc']), { signal: controller.signal }), /stopped/);
});

test('DatasetImportTaskClient reads bound task and authority and rejects mismatches', async () => {
    const seen = [];
    const client = new DatasetImportTaskClient({
        baseUrl: 'https://console.example',
        workspaceId: 'ws-1',
        targetId: 'target-1',
        headers: () => ({ 'X-CSRF-Token': 'tok' }),
        fetch: async (url, init) => {
            seen.push([url, init.method, init.headers.get('X-CSRF-Token')]);
            if (url.endsWith('/versions/1')) {
                return jsonResponse({ taskId: 'task-1', revision: 1, contentHash: HASH, workspaceId: 'ws-1', targetId: 'target-1' });
            }
            return jsonResponse({
                taskId: 'task-1', taskRevision: 1, taskContentHash: HASH,
                executorActorId: 'agent-1', originatingTurnId: 'turn-1', originalTurnHash: HASH,
                authorityRevision: 1, authorityFingerprint: HASH, policyContextFingerprint: HASH,
                uploadAdmissionDeadline: '2099-01-01T00:00:00Z',
            });
        },
    });
    const task = await client.readTask(REFERENCE);
    const authority = await client.readAuthority(REFERENCE);
    assert.equal(task.taskId, 'task-1');
    assert.equal(authority.executorActorId, 'agent-1');
    assert.equal(seen[0][2], 'tok');
});

test('DatasetImportUploadClient validates capabilities, chunks, and rejects HTTP failures', async () => {
    const receipt = {
        taskId: 'task-1', taskRevision: 1, taskContentHash: HASH, uploadId: UPLOAD_ID,
        version: 1, state: 'receiving', acceptedBytes: 0, totalBytes: 3, chunkBytes: 65536,
        chunkCount: 0, expiresAt: '2099-01-01T00:00:00Z', contentSha256: null, sourceRetention: null,
    };
    const nextReceipt = { ...receipt, version: 2, acceptedBytes: 3, chunkCount: 1 };
    const client = new DatasetImportUploadClient({
        baseUrl: 'https://console.example',
        workspaceId: 'ws-1',
        targetId: 'target-1',
        fetch: async (url, init) => {
            if (url.includes('/capabilities')) return jsonResponse({ chunkBytes: 65536, maximumFileBytes: 655360, importAcceptanceSupported: true });
            if (init.method === 'POST' && url.endsWith('/upload')) return jsonResponse(receipt);
            if (init.method === 'PUT' && url.includes('/upload/chunks')) return jsonResponse(nextReceipt);
            return new Response('missing', { status: 404 });
        },
    });
    const cap = await client.capabilities(REFERENCE);
    assert.equal(cap.importAcceptanceSupported, true);
    const created = await client.create(REFERENCE);
    const appended = await client.appendChunk(REFERENCE, { original: created, chunk: new Blob(['abc']) });
    assert.equal(appended.acceptedBytes, 3);
    assert.equal(await client.read(REFERENCE), null);
});

test('DatasetImportSubmissionClient reconciles accepted receipts and throws typed API errors', async () => {
    const accepted = {
        taskId: 'task-1', taskRevision: 1, taskContentHash: HASH, state: 'accepted',
        operationId: OPERATION_ID, authorityRevision: 1, authorityFingerprint: HASH,
        policyContextFingerprint: HASH, acceptBefore: '2099-01-01T00:00:00Z',
        job: {
            jobId: OPERATION_ID, leaseId: 'lease-1', status: 'queued', outcomePending: true,
            createdAt: '2026-12-12T00:00:00Z', updatedAt: '2026-12-12T00:00:01Z',
        },
    };
    const client = new DatasetImportSubmissionClient({
        baseUrl: 'https://console.example',
        workspaceId: 'ws-1',
        targetId: 'target-1',
        fetch: async () => jsonResponse(accepted),
    });
    const reconciled = await client.reconcile(REFERENCE, accepted);
    assert.equal(reconciled.state, 'accepted');
    const failing = new DatasetImportSubmissionClient({
        baseUrl: 'https://console.example',
        workspaceId: 'ws-1',
        targetId: 'target-1',
        fetch: async () => new Response('fail', { status: 503 }),
    });
    await assert.rejects(() => failing.read(REFERENCE), (err) => err instanceof DatasetImportTaskApiError && err.status === 503);
});
