import { redirect } from 'next/navigation';

// The predicted-score "Score Estimator" was removed (owner decision, anti-slop audit 001): readiness is an evidence status, not a forecast.
export default function PredictionsPage() {
  redirect('/progress');
}
