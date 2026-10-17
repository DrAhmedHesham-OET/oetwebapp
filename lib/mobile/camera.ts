'use client';

import { Capacitor } from '@capacitor/core';

/**
 * Native camera / photo-library capture for the Paper-Based Writing upload (docs/WRITING-PAPER-BASED.md).
 * Same lazy-plugin style as `haptics.ts`: the Capacitor plugin is imported only on a native shell, so the
 * web bundle never pulls it in eagerly and SSR never touches it.
 */

type NativeCameraModule = typeof import('@capacitor/camera');

let cameraModulePromise: Promise<NativeCameraModule> | null = null;

function loadCameraModule() {
  cameraModulePromise ??= import('@capacitor/camera');
  return cameraModulePromise;
}

export function isNativeCameraAvailable(): boolean {
  try {
    return Capacitor.isNativePlatform();
  } catch {
    return false;
  }
}

function isUserCancel(error: unknown): boolean {
  const message = error instanceof Error ? error.message : typeof error === 'string' ? error : '';
  return /cancel/i.test(message);
}

function base64ToBytes(base64: string): Uint8Array<ArrayBuffer> {
  const binary = atob(base64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i += 1) bytes[i] = binary.charCodeAt(i);
  return bytes;
}

/**
 * Opens the native camera / photo picker (the plugin's own action sheet).
 * Returns the chosen photo as a File, or `null` when the user cancels or the shell is not native.
 * Any other failure (for example a denied permission) is thrown so the caller can fall back to the
 * browser file input and tell the learner; a cancel is never an error.
 *
 * The photo comes back as base64 rather than a file URI: the app WebView loads the remote origin, so
 * fetching the plugin's local `webPath` would have to pass the page's connect-src policy.
 */
export async function captureWithNativeCamera(): Promise<File | null> {
  if (!isNativeCameraAvailable()) return null;

  try {
    const { Camera, CameraResultType, CameraSource } = await loadCameraModule();
    const photo = await Camera.getPhoto({
      quality: 90,
      resultType: CameraResultType.Base64,
      source: CameraSource.Prompt,
      correctOrientation: true,
      width: 2600,
    });
    if (!photo.base64String) return null;

    const format = (photo.format || 'jpeg').toLowerCase();
    const type = format === 'png' ? 'image/png' : format === 'webp' ? 'image/webp' : 'image/jpeg';
    const extension = format === 'png' ? 'png' : format === 'webp' ? 'webp' : 'jpg';
    return new File([base64ToBytes(photo.base64String)], `paper-photo-${Date.now()}.${extension}`, { type });
  } catch (error) {
    if (isUserCancel(error)) return null;
    throw error;
  }
}
