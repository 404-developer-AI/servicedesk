import type { MarketingTag, TagRules } from "@/lib/marketing-api";

/// "at least one of A, B · all of C · none of D"
export function describeRules(rules: TagRules, tags: Pick<MarketingTag, "id" | "name">[]): string {
  const names = (ids: string[]) => ids.map((id) => tags.find((t) => t.id === id)?.name ?? "…").join(", ");
  return [
    rules.anyTagIds.length > 0 && `at least one of ${names(rules.anyTagIds)}`,
    rules.allTagIds.length > 0 && `all of ${names(rules.allTagIds)}`,
    rules.noneTagIds.length > 0 && `none of ${names(rules.noneTagIds)}`,
  ].filter(Boolean).join(" · ");
}
