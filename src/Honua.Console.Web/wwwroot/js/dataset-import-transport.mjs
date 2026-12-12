import { hashDatasetImportFile } from './dataset-import-hash.mjs';

export { hashDatasetImportFile };

const MAX_CHUNK_BYTES = 4 * 1024 * 1024;
const MIN_CHUNK_BYTES = 65536;
const MAX_CHUNKS = 65536;
const TERMINAL_JOB_STATUSES = ['succeeded', 'failed', 'cancelled'];
const VALID_JOB_STATUSES = ['queued', 'provisioning', 'running', ...TERMINAL_JOB_STATUSES];

export class DatasetImportTaskApiError extends Error {
    constructor(status) {
        super(`Dataset import request failed with HTTP ${status}.`);
        this.name = 'DatasetImportTaskApiError';
        this.status = status;
    }
}

const isDigest = (v) => typeof v === 'string' && v.length === 64 && /^[a-f0-9]{64}$/.test(v);
const isHex32 = (v) => typeof v === 'string' && v.length === 32 && /^[a-f0-9]{32}$/.test(v);
const isPositiveInt = (v) => Number.isSafeInteger(v) && v > 0;
const isDate = (v) => typeof v === 'string' && Number.isFinite(Date.parse(v));
const isChunkBytes = (v) => Number.isSafeInteger(v) && v >= MIN_CHUNK_BYTES && v <= MAX_CHUNK_BYTES;

function validText(value) {
    return typeof value === 'string' && value.length > 0 && value.length <= 256
        && value.trim() === value && !/[\u0000-\u001f\u007f-\u009f]/.test(value);
}

function validId(value) {
    if (!validText(value)) throw new TypeError('A bounded canonical identity is required.');
}

function pinReference(reference) {
    if (!reference) throw new TypeError('An immutable task reference is required.');
    validId(reference.taskId);
    if (!isPositiveInt(reference.revision) || !isDigest(reference.contentHash)) {
        throw new TypeError('A positive revision and lowercase whole SHA-256 task hash are required.');
    }
    return { taskId: reference.taskId, revision: reference.revision, contentHash: reference.contentHash };
}

function taskPath(reference) {
    return `/dataset-import-tasks/${encodeURIComponent(reference.taskId)}/versions/${reference.revision}`;
}

class WorkspaceTransport {
    constructor(options) {
        const base = new URL(options.baseUrl);
        if (!/^https?:$/.test(base.protocol) || base.username || base.password || base.search || base.hash) {
            throw new TypeError('A deployment HTTP(S) URL without credentials, query or fragment is required.');
        }
        validId(options.workspaceId);
        validId(options.targetId);
        if (options.originatingTurnId !== undefined) validId(options.originatingTurnId);
        this.base = `${base.href.replace(/\/$/, '')}/api/v1/agent/workspaces/${encodeURIComponent(options.workspaceId)}`;
        this.workspaceId = options.workspaceId;
        this.originatingTurnId = options.originatingTurnId;
        this.fetcher = options.fetch ?? globalThis.fetch.bind(globalThis);
        this.headers = options.headers;
    }

    async send({ suffix, method, body, signal, allowMissing = false, contentType = 'application/json' }) {
        const headers = new Headers(await this.headers?.());
        headers.set('Accept', 'application/json');
        headers.delete('X-Honua-Workspace');
        headers.delete('X-Honua-Turn');
        if (this.originatingTurnId !== undefined) {
            headers.set('X-Honua-Workspace', this.workspaceId);
            headers.set('X-Honua-Turn', this.originatingTurnId);
        }
        if (body !== undefined) headers.set('Content-Type', contentType);
        const response = await this.fetcher(`${this.base}${suffix}`, { method, headers, body, signal, redirect: 'error' });
        if (allowMissing && response.status === 404) return null;
        if (!response.ok) throw new DatasetImportTaskApiError(response.status);
        return await response.json();
    }
}

export class DatasetImportTaskClient {
    constructor(options) {
        this.transport = new WorkspaceTransport(options);
        this.workspaceId = options.workspaceId;
        this.targetId = options.targetId;
    }

    async readTask(reference, signal) {
        const pinned = pinReference(reference);
        const task = await this.transport.send({ suffix: taskPath(pinned), method: 'GET', signal, allowMissing: true });
        if (task !== null) this.assertBoundTask(task, pinned);
        return task;
    }

    async readAuthority(reference, signal) {
        const pinned = pinReference(reference);
        const suffix = `${taskPath(pinned)}/authority?contentHash=${pinned.contentHash}`;
        const descriptor = await this.transport.send({ suffix, method: 'GET', signal, allowMissing: true });
        if (descriptor !== null) assertAuthority(descriptor, pinned);
        return descriptor;
    }

    assertBoundTask(task, pinned) {
        if (!task || task.workspaceId !== this.workspaceId || task.targetId !== this.targetId) {
            throw new Error('Import task response changed workspace or deployment target.');
        }
        pinReference({ taskId: task.taskId, revision: task.revision, contentHash: task.contentHash });
        if (task.taskId !== pinned.taskId || task.revision !== pinned.revision || task.contentHash !== pinned.contentHash) {
            throw new Error('Import task response changed the immutable task binding.');
        }
    }
}

function assertAuthority(d, pinned) {
    const valid = d.taskId === pinned.taskId && d.taskRevision === pinned.revision
        && d.taskContentHash === pinned.contentHash && isPositiveInt(d.authorityRevision)
        && isDigest(d.authorityFingerprint) && isDigest(d.policyContextFingerprint)
        && isDigest(d.originalTurnHash) && typeof d.executorActorId === 'string' && d.executorActorId.length > 0
        && typeof d.originatingTurnId === 'string' && d.originatingTurnId.length > 0
        && isDate(d.uploadAdmissionDeadline)
        && (d.preparedOperationId == null || isHex32(d.preparedOperationId));
    if (!valid) throw new Error('Import authority response changed the immutable task binding.');
}

function sameRetention(left, right) {
    if (left == null || right == null) return left == null && right == null;
    return left.bytes === right.bytes && left.sha256 === right.sha256
        && (left.expiresAt ?? null) === (right.expiresAt ?? null);
}

function matchesUploadSession(value, original) {
    if (value.uploadId !== original.uploadId || value.totalBytes !== original.totalBytes
        || value.chunkBytes !== original.chunkBytes || value.expiresAt !== original.expiresAt
        || value.version < original.version || value.acceptedBytes < original.acceptedBytes
        || (original.state !== 'receiving' && value.state !== original.state)
        || (original.state === 'cancelled' && value.acceptedBytes !== original.acceptedBytes)
        || (original.contentSha256 != null && value.contentSha256 !== original.contentSha256)) {
        return false;
    }
    return value.version !== original.version || (value.acceptedBytes === original.acceptedBytes
        && value.state === original.state && (value.contentSha256 ?? null) === (original.contentSha256 ?? null)
        && sameRetention(value.sourceRetention, original.sourceRetention));
}

function validateUploadReceipt(value, reference, session) {
    const validRange = value && value.taskId === reference.taskId && value.taskRevision === reference.revision
        && value.taskContentHash === reference.contentHash && isHex32(value.uploadId)
        && (session === undefined || matchesUploadSession(value, session))
        && isPositiveInt(value.version) && isPositiveInt(value.totalBytes) && isChunkBytes(value.chunkBytes)
        && value.totalBytes <= value.chunkBytes * MAX_CHUNKS
        && Number.isSafeInteger(value.acceptedBytes) && value.acceptedBytes >= 0 && value.acceptedBytes <= value.totalBytes
        && value.chunkCount === Math.ceil(value.acceptedBytes / value.chunkBytes)
        && value.acceptedBytes === Math.min(value.chunkCount * value.chunkBytes, value.totalBytes)
        && ['receiving', 'sealed', 'cancelled'].includes(value.state) && isDate(value.expiresAt)
        && (value.state === 'sealed'
            ? value.acceptedBytes === value.totalBytes && isDigest(value.contentSha256)
            : value.contentSha256 == null);
    if (!validRange) throw new Error('The transfer receipt changed its immutable task/session binding or canonical byte range.');
    if (session?.sourceRetention !== undefined && !sameRetention(value.sourceRetention, session.sourceRetention)) {
        throw new Error('The original retained source receipt changed.');
    }
    const retention = value.sourceRetention;
    if (retention != null && (value.state !== 'sealed' || retention.bytes !== value.totalBytes
        || retention.sha256 !== value.contentSha256 || (retention.expiresAt != null && !isDate(retention.expiresAt)))) {
        throw new Error('The retained source receipt does not match the sealed original bytes.');
    }
}

function captureUploadSession(original, reference) {
    validateUploadReceipt(original, reference);
    const retention = original.sourceRetention;
    return {
        uploadId: original.uploadId, version: original.version, state: original.state,
        acceptedBytes: original.acceptedBytes, totalBytes: original.totalBytes,
        chunkBytes: original.chunkBytes, expiresAt: original.expiresAt, contentSha256: original.contentSha256,
        ...(retention == null ? {} : {
            sourceRetention: { bytes: retention.bytes, sha256: retention.sha256, expiresAt: retention.expiresAt ?? null },
        }),
    };
}

export class DatasetImportUploadClient {
    constructor(options) {
        this.transport = new WorkspaceTransport(options);
    }

    async capabilities(reference, signal) {
        const pinned = pinReference(reference);
        const suffix = `${taskPath(pinned)}/upload/capabilities?contentHash=${pinned.contentHash}`;
        const value = await this.transport.send({ suffix, method: 'GET', signal, allowMissing: true });
        if (value !== null && (!isChunkBytes(value.chunkBytes) || !isPositiveInt(value.maximumFileBytes)
            || value.maximumFileBytes > value.chunkBytes * MAX_CHUNKS
            || typeof value.importAcceptanceSupported !== 'boolean')) {
            throw new Error('The host returned an unsupported transfer capability contract.');
        }
        return value;
    }

    async read(reference, signal) {
        const pinned = pinReference(reference);
        const suffix = `${taskPath(pinned)}/upload?contentHash=${pinned.contentHash}`;
        const value = await this.transport.send({ suffix, method: 'GET', signal, allowMissing: true });
        if (value !== null) validateUploadReceipt(value, pinned);
        return value;
    }

    async reconcile(reference, original, signal) {
        const pinned = pinReference(reference);
        const session = captureUploadSession(original, pinned);
        const suffix = `${taskPath(pinned)}/upload?contentHash=${pinned.contentHash}`;
        const value = await this.transport.send({ suffix, method: 'GET', signal, allowMissing: true });
        if (value !== null) validateUploadReceipt(value, pinned, session);
        return value;
    }

    async create(reference, signal) {
        const pinned = pinReference(reference);
        const body = JSON.stringify({ taskContentHash: pinned.contentHash });
        const value = await this.transport.send({ suffix: `${taskPath(pinned)}/upload`, method: 'POST', body, signal });
        validateUploadReceipt(value, pinned);
        return value;
    }

    async appendChunk(reference, { original, chunk }, signal) {
        const pinned = pinReference(reference);
        const session = captureUploadSession(original, pinned);
        const expected = Math.min(session.chunkBytes, session.totalBytes - session.acceptedBytes);
        if (session.state !== 'receiving' || expected < 1 || chunk.size !== expected) {
            throw new TypeError('Exactly one original next chunk is required.');
        }
        const sha256 = await hashDatasetImportFile(chunk, { signal });
        const suffix = `${taskPath(pinned)}/upload/chunks?contentHash=${pinned.contentHash}`
            + `&expectedVersion=${session.version}&offset=${session.acceptedBytes}&sha256=${sha256}`;
        const value = await this.transport.send({
            suffix, method: 'PUT', body: chunk, signal, contentType: 'application/octet-stream',
        });
        validateUploadReceipt(value, pinned, session);
        return value;
    }

    async seal(reference, original, signal) {
        return await this.mutate({ reference, original, action: '/seal', signal });
    }

    async retainSource(reference, original, signal) {
        return await this.mutate({ reference, original, action: '/source', signal });
    }

    async cancel(reference, original, signal) {
        const pinned = pinReference(reference);
        const session = captureUploadSession(original, pinned);
        const suffix = `${taskPath(pinned)}/upload?contentHash=${pinned.contentHash}&expectedVersion=${session.version}`;
        const value = await this.transport.send({ suffix, method: 'DELETE', signal });
        validateUploadReceipt(value, pinned, session);
        return value;
    }

    async mutate({ reference, original, action, signal }) {
        const pinned = pinReference(reference);
        const session = captureUploadSession(original, pinned);
        const body = JSON.stringify({ taskContentHash: pinned.contentHash, expectedVersion: session.version });
        const value = await this.transport.send({ suffix: `${taskPath(pinned)}/upload${action}`, method: 'POST', body, signal });
        validateUploadReceipt(value, pinned, session);
        return value;
    }
}

function submissionError() {
    return new Error('Submission response changed the original task, authority, operation or accepted job receipt.');
}

function outputKey(output) {
    return output == null ? 'null'
        : JSON.stringify([output.schema, output.physicalTableName, output.featureCount, output.detectedSrid ?? null]);
}

function validateSubmissionJob(job, operationId) {
    const terminal = TERMINAL_JOB_STATUSES.includes(job?.status);
    const valid = job && job.jobId === operationId && validText(job.leaseId)
        && VALID_JOB_STATUSES.includes(job.status) && isDate(job.createdAt) && isDate(job.updatedAt)
        && Date.parse(job.updatedAt) >= Date.parse(job.createdAt)
        && (job.completedAt == null || (isDate(job.completedAt) && terminal))
        && (job.percentComplete == null || (Number.isFinite(job.percentComplete) && job.percentComplete >= 0 && job.percentComplete <= 100))
        && (job.errorCode == null || (job.status === 'failed' && job.errorCode === 'import-failed'))
        && (job.outcomePending === undefined || (typeof job.outcomePending === 'boolean' && !(job.outcomePending && terminal)));
    if (!valid) throw submissionError();
    if (job.status === 'succeeded' && job.output == null) throw submissionError();
    if (job.output != null) validateSubmissionOutput(job);
}

function validateSubmissionOutput(job) {
    const out = job.output;
    const valid = job.status === 'succeeded' && validText(out.schema) && validText(out.physicalTableName)
        && Number.isSafeInteger(out.featureCount) && out.featureCount >= 0 && out.featureCount <= 2147483647
        && (out.detectedSrid == null || (Number.isInteger(out.detectedSrid) && out.detectedSrid >= -2147483648 && out.detectedSrid <= 2147483647));
    if (!valid) throw submissionError();
}

function validateSubmission(value, reference) {
    if (!value || value.taskId !== reference.taskId || value.taskRevision !== reference.revision
        || value.taskContentHash !== reference.contentHash
        || !['not-prepared', 'prepared', 'accepted'].includes(value.state)) {
        throw submissionError();
    }
    if (value.state === 'not-prepared') {
        const extra = [value.operationId, value.authorityRevision, value.authorityFingerprint,
            value.policyContextFingerprint, value.acceptBefore, value.job];
        if (extra.some((item) => item != null)) throw submissionError();
        return;
    }
    if (!isHex32(value.operationId) || !isPositiveInt(value.authorityRevision)
        || !isDigest(value.authorityFingerprint) || !isDigest(value.policyContextFingerprint)
        || !isDate(value.acceptBefore)) {
        throw submissionError();
    }
    if (value.state === 'prepared') {
        if (value.job != null) throw submissionError();
        return;
    }
    validateSubmissionJob(value.job, value.operationId);
}

function assertSubmissionUnchanged(before, value) {
    if (before.state === 'not-prepared') return;
    if (value.state === 'not-prepared' || value.operationId !== before.operationId
        || value.authorityRevision !== before.authorityRevision
        || value.authorityFingerprint !== before.authorityFingerprint
        || value.policyContextFingerprint !== before.policyContextFingerprint
        || value.acceptBefore !== before.acceptBefore) {
        throw submissionError();
    }
    if (before.state !== 'accepted') return;
    if (value.state !== 'accepted' || value.job.jobId !== before.job.jobId
        || value.job.leaseId !== before.job.leaseId || value.job.createdAt !== before.job.createdAt) {
        throw submissionError();
    }
    if (TERMINAL_JOB_STATUSES.includes(before.job.status)
        && (value.job.status !== before.job.status || outputKey(value.job.output) !== outputKey(before.job.output)
            || value.job.completedAt !== before.job.completedAt || value.job.errorCode !== before.job.errorCode)) {
        throw submissionError();
    }
}

export class DatasetImportSubmissionClient {
    constructor(options) {
        this.transport = new WorkspaceTransport(options);
    }

    async read(reference, signal) {
        const pinned = pinReference(reference);
        const suffix = `${taskPath(pinned)}/submission?contentHash=${pinned.contentHash}`;
        const value = await this.transport.send({ suffix, method: 'GET', signal, allowMissing: true });
        if (value !== null) validateSubmission(value, pinned);
        return value;
    }

    async reconcile(reference, original, signal) {
        const pinned = pinReference(reference);
        const before = structuredClone(original);
        validateSubmission(before, pinned);
        const value = await this.read(pinned, signal);
        if (value !== null) assertSubmissionUnchanged(before, value);
        return value;
    }

    async submit(reference, reviewed, signal) {
        const pinned = pinReference(reference);
        const validReview = reviewed && reviewed.taskId === pinned.taskId && reviewed.taskRevision === pinned.revision
            && reviewed.taskContentHash === pinned.contentHash && isPositiveInt(reviewed.authorityRevision)
            && isDigest(reviewed.authorityFingerprint) && isDigest(reviewed.policyContextFingerprint)
            && isDate(reviewed.uploadAdmissionDeadline)
            && (reviewed.preparedOperationId == null || isHex32(reviewed.preparedOperationId));
        if (!validReview) throw new TypeError('An exact reviewed task authority and original admission deadline are required.');
        const body = JSON.stringify({
            taskContentHash: pinned.contentHash,
            authorityRevision: reviewed.authorityRevision,
            authorityFingerprint: reviewed.authorityFingerprint,
            policyContextFingerprint: reviewed.policyContextFingerprint,
        });
        const value = await this.transport.send({ suffix: `${taskPath(pinned)}/submission`, method: 'POST', body, signal });
        validateSubmission(value, pinned);
        if (value.state === 'not-prepared' || value.authorityRevision !== reviewed.authorityRevision
            || value.authorityFingerprint !== reviewed.authorityFingerprint
            || value.policyContextFingerprint !== reviewed.policyContextFingerprint
            || Date.parse(value.acceptBefore) !== Date.parse(reviewed.uploadAdmissionDeadline)
            || (reviewed.preparedOperationId != null && value.operationId !== reviewed.preparedOperationId)) {
            throw submissionError();
        }
        return value;
    }
}
