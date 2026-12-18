import { useQuery } from "@tanstack/react-query";
import { marketingMailingKeys, marketingMailingsApi } from "@/lib/marketing-mailings-api";

/// Why mail waits, and how much needs a person.
export function useMarketingStatus() {
  return useQuery({ queryKey: marketingMailingKeys.status(), queryFn: marketingMailingsApi.status, refetchInterval: 60_000 }).data;
}
