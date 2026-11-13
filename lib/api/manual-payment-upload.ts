/**
 * Upload of a manual-payment proof (transfer screenshot / receipt) with REAL progress.
 *
 * Raw progress upload: this is the allowed exception to "HTTP calls go through apiClient" (fetch cannot report
 * upload progress). It reuses the shared pipeline pieces so auth, CSRF, device id and `ApiError` mapping stay
 * identical: `getHeaders` (bearer token refresh + csrf), `resolveApiUploadUrl`, `ApiError`.
 *
 * The upload is the FIRST step of a manual payment: the file lands in private platform storage and the server
 * returns a `proofId`. Submission then references that id; a failed, aborted or unfinished upload never
 * produces a proof id, so it can never become a submitted claim.
 */
import { ApiError, getHeaders, resolveApiUploadUrl } from '@/lib/api/client';
import type { ManualPaymentProofUploadDto } from '@/lib/api/billing-expansion';

const UPLOAD_PATH = '/v1/billing/manual-payments/proofs';
/** A 10 MB image on a weak mobile connection needs far longer than the 30 s API default. */
const UPLOAD_TIMEOUT_MS = 180_000;

export interface UploadManualPaymentProofOptions {
  /** Called with 0-100 as bytes leave the device. */
  onProgress?: (percent: number) => void;
  signal?: AbortSignal;
}

function isRetryableStatus(status: number): boolean {
  return status >= 500 || status === 408 || status === 429;
}

export async function uploadManualPaymentProof(
  file: File,
  options: UploadManualPaymentProofOptions = {},
): Promise<ManualPaymentProofUploadDto> {
  const { onProgress, signal } = options;

  if (signal?.aborted) {
    throw new DOMException('The upload was cancelled.', 'AbortError');
  }

  const headers = new Headers(await getHeaders(UPLOAD_PATH, undefined, { json: false }));
  // The learner may have removed or replaced the file while the sign-in token was being refreshed: an abort that
  // already fired will not fire again, so without this check the cancelled file would still be sent and stored.
  if (signal?.aborted) {
    throw new DOMException('The upload was cancelled.', 'AbortError');
  }
  // The browser sets the multipart boundary itself.
  headers.delete('Content-Type');

  const body = new FormData();
  body.append('file', file, file.name || 'payment-proof');

  return new Promise<ManualPaymentProofUploadDto>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', resolveApiUploadUrl(UPLOAD_PATH));
    xhr.withCredentials = true;
    xhr.timeout = UPLOAD_TIMEOUT_MS;
    headers.forEach((value, key) => {
      try {
        xhr.setRequestHeader(key, value);
      } catch {
        // A forbidden header name is never needed for this call.
      }
    });

    const onAbort = () => xhr.abort();
    const cleanup = () => signal?.removeEventListener('abort', onAbort);
    signal?.addEventListener('abort', onAbort, { once: true });

    xhr.upload.onprogress = (event) => {
      if (event.lengthComputable && event.total > 0) {
        onProgress?.(Math.min(99, Math.round((event.loaded / event.total) * 100)));
      }
    };

    xhr.onload = () => {
      cleanup();
      const status = xhr.status;
      let parsed: Record<string, unknown> | null = null;
      try {
        parsed = xhr.responseText ? (JSON.parse(xhr.responseText) as Record<string, unknown>) : null;
      } catch {
        parsed = null;
      }

      if (status >= 200 && status < 300) {
        const proofId = typeof parsed?.proofId === 'string' ? parsed.proofId : '';
        if (!proofId) {
          // A 2xx without a proof id is not a stored proof: fail closed.
          reject(new ApiError(502, 'manual_payment_upload_invalid', 'The upload did not finish. Please try again.', true));
          return;
        }
        onProgress?.(100);
        resolve({
          proofId,
          contentType: typeof parsed?.contentType === 'string' ? parsed.contentType : file.type,
          sizeBytes: typeof parsed?.sizeBytes === 'number' ? parsed.sizeBytes : file.size,
        });
        return;
      }

      const code = typeof parsed?.code === 'string'
        ? parsed.code
        : status === 401 ? 'not_authenticated' : status === 403 ? 'forbidden' : 'unknown_error';
      const message = typeof parsed?.message === 'string'
        ? parsed.message
        : typeof parsed?.title === 'string' ? parsed.title : `Request failed: ${status}`;
      const fieldErrors = Array.isArray(parsed?.fieldErrors)
        ? (parsed?.fieldErrors as Array<{ field: string; code: string; message: string }>)
        : [];
      reject(new ApiError(status, code, message, isRetryableStatus(status), fieldErrors));
    };

    xhr.onerror = () => {
      cleanup();
      reject(new ApiError(0, 'network_error', 'Unable to connect to the server. Please check your internet connection.', true));
    };
    xhr.ontimeout = () => {
      cleanup();
      reject(new ApiError(408, 'request_timeout', 'The upload took too long. Please try again.', true));
    };
    xhr.onabort = () => {
      cleanup();
      reject(new DOMException('The upload was cancelled.', 'AbortError'));
    };

    xhr.send(body);
  });
}
