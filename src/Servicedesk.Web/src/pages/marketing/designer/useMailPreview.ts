import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useDebounced } from "@/hooks/useDebounced";
import { marketingTemplateKeys, marketingTemplatesApi, type MailContent } from "@/lib/marketing-templates-api";

/// The server's rendering and checks of the mail being edited.
export function useMailPreview(content: MailContent, withoutNames: boolean) {
  const shown = useDebounced(content, 400);
  return useQuery({
    queryKey: marketingTemplateKeys.preview(shown, withoutNames),
    queryFn: () => marketingTemplatesApi.preview(shown, withoutNames),
    placeholderData: keepPreviousData,
    gcTime: 30_000,
    retry: false,
  });
}
