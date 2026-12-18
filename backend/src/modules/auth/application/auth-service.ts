import { randomUUID } from 'node:crypto';
import type { RoleName, TokenService } from '../../../platform/security/tokens.js';
import { AppError, err, ok } from '../../../shared-kernel/index.js';
import type { Clock, Result } from '../../../shared-kernel/index.js';

export interface UserRecord {
  idUser: number;
  role: RoleName;
  email: string;
  fullName: string;
  phone: string | null;
  isActive: boolean;
  /** Cuenta de invitado: compra sin contraseña y sin registrarse (V0013) */
  isGuest: boolean;
}

/** Puerto de acceso a datos de las cuentas de invitado; el adaptador SQL llama a SP_Users_* y SP_Tokens_*. */
export interface AuthRepositoryPort {
  findById(idUser: number): Promise<UserRecord | null>;
  saveRefreshToken(input: {
    idUser: number;
    idFamily: string;
    tokenHash: string;
    expiresAt: Date;
  }): Promise<void>;
  /** Crea una cuenta de invitado y devuelve su identificador */
  createGuest(): Promise<number>;
  setGuestContact(input: {
    idUser: number;
    email: string;
    fullName: string;
    phone: string | null;
  }): Promise<void>;
}

export interface Session {
  accessToken: string;
  refreshToken: string;
  /** Segundos de vida del access token, para que el cliente programe la renovación */
  expiresIn: number;
  user: UserRecord;
}

export interface GuestContactCommand {
  email: string;
  fullName: string;
  phone: string | null;
}

/**
 * Casos de uso de las cuentas de invitado. El inicio de sesión, la renovación y el cierre de sesión los sirve el backend .NET, que
 * comparte con este las mismas tablas y el mismo formato de token.
 */
export class AuthService {
  constructor(
    private readonly repository: AuthRepositoryPort,
    private readonly tokens: TokenService,
    private readonly clock: Clock,
    private readonly accessMinutes: number,
  ) {}

  /**
   * Abre la sesión de un invitado: crea la cuenta de invitado y le da una familia de tokens propia, igual que un inicio de
   * sesión. No hay contraseña ni correo todavía; los datos de contacto llegan después, al pedirlos el checkout.
   */
  async startGuest(): Promise<Session> {
    const idUser = await this.repository.createGuest();
    const user = await this.repository.findById(idUser);
    if (user === null) throw new Error('The guest account was not found right after creating it');
    const refresh = this.tokens.newRefreshToken();
    await this.repository.saveRefreshToken({
      idUser,
      idFamily: randomUUID(),
      tokenHash: refresh.hash,
      expiresAt: refresh.expiresAt,
    });
    return this.session(user, refresh.token);
  }

  /** Guarda el nombre, el correo y el teléfono del invitado; la base de datos rechaza los correos de cuentas registradas. */
  async setGuestContact(
    idUser: number,
    contact: GuestContactCommand,
  ): Promise<Result<UserRecord, AppError>> {
    await this.repository.setGuestContact({ idUser, ...contact });
    return this.profile(idUser);
  }

  async profile(idUser: number): Promise<Result<UserRecord, AppError>> {
    const user = await this.repository.findById(idUser);
    return user === null ? err(new AppError(404, 'NOT_FOUND', 'User not found')) : ok(user);
  }

  private async session(user: UserRecord, refreshToken: string): Promise<Session> {
    const accessToken = await this.tokens.signAccess({ idUser: user.idUser, role: user.role });
    return {
      accessToken,
      refreshToken,
      expiresIn: this.accessMinutes * 60,
      user: {
        idUser: user.idUser,
        role: user.role,
        email: user.email,
        fullName: user.fullName,
        phone: user.phone,
        isActive: user.isActive,
        isGuest: user.isGuest,
      },
    };
  }
}
