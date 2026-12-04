/** Display names only; request IDs and persisted provenance remain canonical. */
export function assistantModelLabel(model: string): string {
  const labels: Record<string, string> = {
    'chatgpt_web|GPT-6.2': 'ChatGPT 6.2 Sol · Extra High',
    'chatgpt_web|GPT-6': 'ChatGPT 6 Sol',
    'gemini_web|3.8 Flash High': 'Gemini 3.8 Flash High',
    deepseek_web: 'Deepseek',
    'claude-sonnet-5-5': 'Claude Sonnet 5.5',
    'claude-haiku-5-5': 'Claude Haiku 5.5',
    'claude-opus-5-5': 'Claude Opus 5.5',
    'claude-fable-5-1': 'Claude Fable 5.1',
    'glm-5.3-flash': 'GLM 5.3 Flash',
  };
  const [native, effort] = model.split('|effort=');
  return labels[native] ? `${labels[native]}${effort ? ` · ${effort}` : ''}` : model;
}

/** Plain-language name for a reasoning-effort value. */
export function assistantEffortLabel(effort: string): string {
  const labels: Record<string, string> = { low: 'Low', medium: 'Medium', high: 'High', xhigh: 'Extra high', max: 'Max' };
  return labels[effort] ?? effort;
}
