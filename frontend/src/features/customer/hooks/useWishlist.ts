import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { wishlistService } from "@/services/wishlist.service";
import { useAuthStore } from "@/stores/authStore";
import { hasRole, ROLES } from "@/utils/roleUtils";

export const WISHLIST_QUERY_KEY = ["customer", "wishlist"] as const;

export function useMyWishlist() {
  const isAuthenticated = useAuthStore((s) => s.isAuthenticated);
  const user = useAuthStore((s) => s.user);
  const isCustomer = isAuthenticated && hasRole(user, ROLES.CUSTOMER);

  return useQuery({
    queryKey: WISHLIST_QUERY_KEY,
    queryFn: () => wishlistService.getMyWishlist(),
    enabled: isCustomer,
    staleTime: 60_000,
  });
}

export function useToggleWishlistMutation() {
  const queryClient = useQueryClient();

  return useMutation({
    mutationFn: async ({
      productId,
      currentlyWishlisted,
    }: {
      productId: number;
      currentlyWishlisted: boolean;
    }) => {
      if (currentlyWishlisted) {
        return wishlistService.removeItem(productId);
      }
      return wishlistService.addItem(productId);
    },
    onSuccess: (updated) => {
      queryClient.setQueryData(WISHLIST_QUERY_KEY, updated);
    },
  });
}
