import { useMutation, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { errorMessage } from "@/lib/http";
import { MARKETING_KEY } from "@/lib/marketing-api";

/// A write on the Marketing page: refreshes every Marketing list (counts on
/// one tab depend on the others) and shows the server's reason on failure.
export function useMarketingMutation<V, R = unknown>(
  mutationFn: (vars: V) => Promise<R>,
  opts: { success?: string; failure: string; onDone?: (result: R) => void },
) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn,
    onSuccess: (result) => {
      void qc.invalidateQueries({ queryKey: MARKETING_KEY });
      if (opts.success) toast.success(opts.success);
      opts.onDone?.(result);
    },
    onError: (err) => toast.error(errorMessage(err, opts.failure)),
  });
}
