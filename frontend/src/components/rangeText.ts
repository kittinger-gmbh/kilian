const NUMBER_PATTERN = /^-?\d+(?:[.,]\d+)?$/;

const numberOf = (text: string): number | undefined => {
  const trimmed = text.trim();
  return NUMBER_PATTERN.test(trimmed) ? Number(trimmed.replace(",", ".")) : undefined;
};

/**
 * The texts of a from/to range in the right order: a reversed range ("20" to "5") is swapped, so a filter typed the
 * wrong way round still works. Empty or unusable text is left as it is.
 */
export function orderedRange(from: string, to: string): [string, string] {
  const low = numberOf(from);
  const high = numberOf(to);
  return low !== undefined && high !== undefined && low > high ? [to, from] : [from, to];
}
