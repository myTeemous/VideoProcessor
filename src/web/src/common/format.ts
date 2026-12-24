/**
 * Seconds as m:ss or h:mm:ss, keeping any fraction to the millisecond: 59.6 → "0:59.6", 3725 → "1:02:05". Rounds down,
 * so a duration shown as a limit is one the Video reaches: 4.0336 → "0:04.033", never "0:04.034".
 */
export function formatTime(seconds: number): string {
  // The small allowance keeps binary fractions such as 1.005 × 1000 = 1004.999… from losing a millisecond.
  const millis = Math.floor(seconds * 1000 + 1e-6);
  const whole = Math.floor(millis / 1000);
  const fraction = millis % 1000 === 0 ? '' : `.${String(millis % 1000).padStart(3, '0')}`.replace(/0+$/, '');
  const h = Math.floor(whole / 3600);
  const m = Math.floor((whole % 3600) / 60);
  const s = `${String(whole % 60).padStart(2, '0')}${fraction}`;
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${s}` : `${m}:${s}`;
}

/** 3_250_000 → "3.1 MB". */
export function formatBytes(bytes: number): string {
  const units = ['bytes', 'KB', 'MB', 'GB', 'TB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return unit === 0 ? `${value} ${units[0]}` : `${value.toFixed(1)} ${units[unit]}`;
}
