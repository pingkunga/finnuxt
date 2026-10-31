namespace PortfolioTracker.Application.Common.Exceptions;

public class NotFoundException(string message) : Exception(message);
public class ValidationException(string message) : Exception(message);
public class DuplicateNameException(string message) : Exception(message);
public class EmailAlreadyRegisteredException() : Exception("Email already registered.");
public class InvalidCredentialsException() : Exception("Invalid email or password.");
public class InvalidRefreshTokenException() : Exception("Invalid refresh token.");
public class RegistrationClosedException() : Exception("ปิดรับสมัครสมาชิก หรือรหัสเชิญไม่ถูกต้อง");
