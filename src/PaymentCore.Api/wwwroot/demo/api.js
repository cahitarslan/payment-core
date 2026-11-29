// A thin fetch wrapper that keeps the whole HTTP exchange, so the page can show
// exactly what was sent and what came back.

export class RateLimitedError extends Error {
  constructor(retryAfter) {
    super("rate_limited");
    this.retryAfter = retryAfter;
  }
}

export async function call(method, path, { body, key } = {}) {
  const headers = { Accept: "application/json" };
  if (body) headers["Content-Type"] = "application/json";
  if (key) headers["Idempotency-Key"] = key;

  const started = performance.now();
  const response = await fetch(path, { method, headers, body: body ? JSON.stringify(body) : undefined });
  const text = await response.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* not JSON: keep text */ }

  return {
    method, path, headers, body,
    status: response.status,
    replayed: response.headers.get("Idempotent-Replayed") === "true",
    retryAfter: Number(response.headers.get("Retry-After")) || 0,
    json, text,
    ms: Math.round(performance.now() - started),
  };
}

/** Like call, but throws on anything that is not a success, so setup steps can stop early. */
export async function must(method, path, options) {
  const exchange = await call(method, path, options);
  if (exchange.status === 429) throw new RateLimitedError(exchange.retryAfter || 10);
  if (exchange.status >= 400) throw new Error(`${method} ${path} answered ${exchange.status}`);
  return exchange.json;
}

/** What one payment response means for the money. */
export function outcomeOf(exchange) {
  if (exchange.status === 429) return "limited";
  if (exchange.status >= 500 || !exchange.json) return "error";
  if (exchange.replayed) return "replayed";
  if (exchange.json.status === "captured") return "moved";
  if (exchange.json.status === "declined" || exchange.json.code === "insufficient_funds") return "declined";
  return "error";
}
