'use client';

import { useState, type ReactNode } from 'react';
import { errorText } from '@/components/mock-exams/candidate-mock-ui';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Checkbox } from '@/components/ui/form-controls';
import { fetchMockExamStatus, recordMockExamEquipmentCheck } from '@/lib/api/mock-exams';

const MIN_SCREEN_WIDTH = 1024;
const MIN_SCREEN_HEIGHT = 600;
const SILENT_LEVEL = 0.05;

type Check = 'pending' | 'ok' | 'failed';

function Row({ label, state, children }: { label: string; state: Check; children?: ReactNode }) {
  const text = state === 'ok' ? 'Passed' : state === 'failed' ? 'Not passed' : 'Not checked';
  const tone = state === 'ok' ? 'text-success-strong' : state === 'failed' ? 'text-danger-strong' : 'text-muted';
  return (
    <li className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-background-light px-4 py-3">
      <div className="min-w-0 flex-1">
        <p className="text-sm font-semibold text-navy">{label}</p>
        <p className={`text-xs ${tone}`}>{text}</p>
      </div>
      {children}
    </li>
  );
}

/** Pre-exam equipment check: sound, headphones, microphone (Live Virtual Patient only), screen and connection. */
export function CandidateEquipmentCheck({ sittingId, micRequired, onPassed }: { sittingId: string; micRequired: boolean; onPassed: () => void }) {
  const [audio, setAudio] = useState<Check>('pending');
  const [headphones, setHeadphones] = useState(false);
  const [mic, setMic] = useState<Check>('pending');
  const [micLevel, setMicLevel] = useState(0);
  const [micTesting, setMicTesting] = useState(false);
  const [screen, setScreen] = useState<{ width: number; height: number } | null>(null);
  const [connection, setConnection] = useState<Check>('pending');
  const [checkingConnection, setCheckingConnection] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const screenOk = screen ? screen.width >= MIN_SCREEN_WIDTH && screen.height >= MIN_SCREEN_HEIGHT : false;
  const ready = audio === 'ok' && headphones && (!micRequired || mic === 'ok') && screenOk && connection === 'ok';

  const playTone = () => {
    setError(null);
    try {
      const context = new AudioContext();
      const oscillator = context.createOscillator();
      const gain = context.createGain();
      oscillator.frequency.value = 440;
      gain.gain.value = 0.15;
      oscillator.connect(gain).connect(context.destination);
      oscillator.onended = () => void context.close();
      oscillator.start();
      oscillator.stop(context.currentTime + 1.5);
      setAudio('ok');
    } catch {
      setAudio('failed');
      setError('This browser could not play the test sound. Please use an up-to-date Chrome, Edge, Safari or Firefox.');
    }
  };

  const testMicrophone = async () => {
    setMicTesting(true);
    setError(null);
    let stream: MediaStream | null = null;
    let context: AudioContext | null = null;
    try {
      stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      context = new AudioContext();
      const analyser = context.createAnalyser();
      analyser.fftSize = 512;
      context.createMediaStreamSource(stream).connect(analyser);
      const samples = new Uint8Array(analyser.fftSize);
      let peak = 0;
      const until = Date.now() + 4000;
      while (Date.now() < until) {
        await new Promise((resolve) => window.setTimeout(resolve, 100));
        analyser.getByteTimeDomainData(samples);
        let max = 0;
        for (const value of samples) max = Math.max(max, Math.abs(value - 128));
        const level = Math.min(1, max / 64);
        peak = Math.max(peak, level);
        setMicLevel(level);
      }
      setMic(peak > SILENT_LEVEL ? 'ok' : 'failed');
      if (peak <= SILENT_LEVEL) setError('We could not hear your microphone. Speak while the test runs, and check that the right microphone is selected.');
    } catch {
      setMic('failed');
      setError('Microphone access was blocked. Allow the microphone for this site in your browser settings, then test again.');
    } finally {
      stream?.getTracks().forEach((track) => track.stop());
      void context?.close();
      setMicLevel(0);
      setMicTesting(false);
    }
  };

  const checkScreenAndConnection = async () => {
    setScreen({ width: window.screen.width, height: window.screen.height });
    setCheckingConnection(true);
    try {
      const started = performance.now();
      await fetchMockExamStatus();
      setConnection(navigator.onLine && performance.now() - started < 5000 ? 'ok' : 'failed');
    } catch {
      setConnection('failed');
    } finally {
      setCheckingConnection(false);
    }
  };

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      await recordMockExamEquipmentCheck(sittingId, {
        audioPlayed: audio === 'ok',
        headphonesConfirmed: headphones,
        microphoneWorking: mic === 'ok',
        screenSizeOk: screenOk,
        connectionOk: connection === 'ok',
        userAgent: navigator.userAgent,
        screenWidth: screen?.width ?? null,
        screenHeight: screen?.height ?? null,
      });
      onPassed();
    } catch (err) {
      setError(errorText(err, 'The equipment check could not be saved. Please try again.'));
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="space-y-3">
      <ul className="space-y-2">
        <Row label="Sound: play the test tone and check you can hear it" state={audio}>
          <Button size="sm" variant="outline" onClick={playTone}>Play test tone</Button>
        </Row>
        <Row label="Headphones" state={headphones ? 'ok' : 'pending'}>
          <Checkbox label="I am wearing headphones and I heard the tone" checked={headphones} onChange={(event) => setHeadphones(event.target.checked)} />
        </Row>
        {micRequired ? (
          <Row label="Microphone: press Test and speak for a few seconds" state={mic}>
            <div className="flex items-center gap-3">
              <div className="h-2 w-28 rounded-full bg-border" aria-hidden>
                <div className="h-2 rounded-full bg-success" style={{ width: `${Math.round(micLevel * 100)}%` }} />
              </div>
              <Button size="sm" variant="outline" onClick={() => void testMicrophone()} loading={micTesting} disabled={micTesting}>
                Test microphone
              </Button>
            </div>
          </Row>
        ) : null}
        <Row
          label={`Screen (at least ${MIN_SCREEN_WIDTH} x ${MIN_SCREEN_HEIGHT}) and connection`}
          state={screen === null ? 'pending' : screenOk && connection === 'ok' ? 'ok' : connection === 'pending' ? 'pending' : 'failed'}
        >
          <Button size="sm" variant="outline" onClick={() => void checkScreenAndConnection()} loading={checkingConnection} disabled={checkingConnection}>
            Check screen and connection
          </Button>
        </Row>
      </ul>
      {screen && !screenOk ? (
        <InlineAlert variant="warning">
          Your screen is {screen.width} x {screen.height}. Mock Exams are computer-based only: please use a laptop or desktop computer.
        </InlineAlert>
      ) : null}
      {connection === 'failed' ? <InlineAlert variant="warning">Your connection looks slow or offline. Check your internet, then try again.</InlineAlert> : null}
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <Button onClick={() => void save()} loading={saving} disabled={!ready || saving}>
        Confirm equipment check
      </Button>
    </div>
  );
}
