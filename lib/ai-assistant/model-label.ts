/** Display names only; request IDs and persisted provenance remain canonical. */
export function assistantModelLabel(model: string): string {
  const labels: Record<string, string> = {
    'chatgpt_web|GPT-6': 'ChatGPT 6 Sol',
    'gemini_web|3.8 Flash High': 'Gemini 3.8 Flash High',
    deepseek_web: 'Deepseek',
  };
  return labels[model] ?? model;
}
