namespace UniHTN
{
    public enum EEffectType : byte
    {
        /// <summary>
        /// 自定义，由动作执行完后自定义影响结果
        /// </summary>
        Custom,
        
        /// <summary>
        /// new = old + effect 
        /// </summary>
        Add,
        
        /// <summary>
        /// new = old - effect 
        /// </summary>
        Subtract,
        
        /// <summary>
        /// new = old * effect 
        /// </summary>
        Multiply,
        
        /// <summary>
        /// new = old / effect 
        /// </summary>
        Divide,
        
        /// <summary>
        /// new = old % effect 
        /// </summary>
        Modulo,
        
        /// <summary>
        /// new = !old 
        /// </summary>
        Invert,
        
        /// <summary>
        /// new = effect
        /// </summary>
        Set,
        
        /// <summary>
        /// new = 不满足条件的默认值
        /// </summary>
        Unsatisfy,
        
    }
}