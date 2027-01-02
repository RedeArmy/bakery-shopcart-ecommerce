import { z } from 'zod';

// Los mensajes son claves de i18n: el formulario las traduce, así el texto en español vive solo en los recursos.
// Los límites repiten los del API (docs/api/openapi): el servidor sigue siendo quien decide.
const email = z
  .string()
  .trim()
  .min(1, { error: 'auth.validation.emailRequired' })
  .pipe(z.email({ error: 'auth.validation.emailInvalid' }));

const fullName = z
  .string()
  .trim()
  .min(1, { error: 'auth.validation.nameRequired' })
  .max(120, { error: 'auth.validation.nameLong' });

const phone = z
  .string()
  .trim()
  .refine((value) => value === '' || /^[0-9+() -]{6,20}$/.test(value), {
    error: 'auth.validation.phoneInvalid',
  });

export const loginSchema = z.object({
  email,
  password: z.string().min(1, { error: 'auth.validation.passwordRequired' }),
});

const newPassword = z
  .string()
  .min(10, { error: 'auth.validation.passwordShort' })
  .max(128, { error: 'auth.validation.passwordLong' });

export const registerSchema = z.object({
  fullName,
  email,
  phone,
  password: newPassword,
  acceptTerms: z.boolean().refine((accepted) => accepted, { error: 'legal.required' }),
});

export const forgotSchema = z.object({ email });
export const resetSchema = z.object({ password: newPassword });
export const changeSchema = z.object({
  currentPassword: z.string().min(1, { error: 'auth.validation.passwordRequired' }),
  password: newPassword,
});

export type ForgotValues = z.infer<typeof forgotSchema>;
export type ResetValues = z.infer<typeof resetSchema>;
export type ChangeValues = z.infer<typeof changeSchema>;

/** Datos de contacto del invitado: lo que pide el checkout antes de crear el pedido. */
export const guestContactSchema = z.object({ fullName, email, phone });

export type LoginValues = z.infer<typeof loginSchema>;
export type RegisterValues = z.infer<typeof registerSchema>;
export type GuestContactValues = z.infer<typeof guestContactSchema>;

/** El código del segundo factor: seis cifras de la aplicación o un código de recuperación (diez caracteres con un guion). */
export const secondFactorCodeSchema = z.object({
  code: z
    .string()
    .trim()
    .min(1, { error: 'auth.validation.codeRequired' })
    .min(6, { error: 'auth.validation.codeShort' })
    .max(20, { error: 'auth.validation.codeShort' }),
});

export type SecondFactorCodeValues = z.infer<typeof secondFactorCodeSchema>;
